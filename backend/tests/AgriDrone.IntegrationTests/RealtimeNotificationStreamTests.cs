using System.Threading.Channels;
using AgriDrone.Database;
using AgriDrone.Database.Notifications;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Identity.Domain.RefreshSessions;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class RealtimeNotificationStreamTests() : V303H2IntegrationTestBase("realtime_notice")
{
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task CommittedInsertAndFirstReadReachTheVisibleScopeOnBothListeners()
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName);
        var owner = new WebNotificationScope(order.OwnerUserId, order.TenantId, false, false);
        var otherTenant = owner with { TenantId = Guid.NewGuid() };
        var first = new SignalSink([owner, otherTenant]);
        var second = new SignalSink([owner, otherTenant]);
        await using var firstProvider = CreateListenerServices(first);
        await using var secondProvider = CreateListenerServices(second);
        var firstListener = firstProvider.GetServices<IHostedService>().Single();
        var secondListener = secondProvider.GetServices<IHostedService>().Single();
        await firstListener.StartAsync(CancellationToken.None);
        await secondListener.StartAsync(CancellationToken.None);

        try
        {
            await Task.WhenAll(first.Ready.Task, second.Ready.Task).WaitAsync(SignalTimeout);
            var now = DateTimeOffset.UtcNow;
            await using (var rolledBackWriter = CreateContext(DatabaseName))
            await using (var transaction = await rolledBackWriter.Database.BeginTransactionAsync())
            {
                rolledBackWriter.Set<Notification>().Add(Notification.ForV3SurveyRelease(
                    order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, now));
                await rolledBackWriter.SaveChangesAsync();
                await AssertNoNotificationAsync(first);
                await transaction.RollbackAsync();
            }

            await using var writer = CreateContext(DatabaseName);
            var notice = Notification.ForV3SurveyRelease(order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, now);
            writer.Set<Notification>().Add(notice);
            await writer.SaveChangesAsync();
            Assert.Equal(owner, await first.Changes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));
            Assert.Equal(owner, await second.Changes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));

            var store = new WebNotificationStore(writer);
            Assert.True(await store.MarkReadAsync(owner, notice.Id, now, CancellationToken.None));
            Assert.Equal(owner, await first.Changes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));
            Assert.Equal(owner, await second.Changes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));

            Assert.True(await store.MarkReadAsync(owner, notice.Id, now.AddMinutes(1), CancellationToken.None));
            await Task.WhenAll(AssertNoNotificationAsync(first), AssertNoNotificationAsync(second));
        }
        finally
        {
            await Task.WhenAll(firstListener.StopAsync(CancellationToken.None), secondListener.StopAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task RevocationTargetsThePersistedSessionAndLeavesOtherSessionsForThatOwnerActive()
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName);
        await using var db = CreateContext(DatabaseName);
        var membership = await db.Set<TenantMembership>().SingleAsync(item =>
            item.UserId == order.OwnerUserId && item.TenantId == order.TenantId && item.Role == TenantMemberRole.Owner);
        var authVersion = await db.Set<User>().Where(user => user.Id == order.OwnerUserId)
            .Select(user => user.AuthenticationVersion).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        var revoked = RefreshSession.Create(Guid.NewGuid(), order.OwnerUserId, order.TenantId, membership.Id,
            authVersion, now, now.AddDays(1));
        var stillActive = RefreshSession.Create(Guid.NewGuid(), order.OwnerUserId, order.TenantId, membership.Id,
            authVersion, now, now.AddDays(1));
        db.Set<RefreshSession>().AddRange(revoked, stillActive);
        db.Set<RefreshSessionToken>().AddRange(
            RefreshSessionToken.CreateInitial(Guid.NewGuid(), revoked.Id, new string('a', 64), now, now.AddHours(1)),
            RefreshSessionToken.CreateInitial(Guid.NewGuid(), stillActive.Id, new string('b', 64), now, now.AddHours(1)));
        await db.SaveChangesAsync();

        var owner = new WebNotificationScope(order.OwnerUserId, order.TenantId, false, false);
        var session = new RealtimeSessionScope(revoked.Id, membership.Id, owner);
        var reader = new RealtimeSessionReader(db, TimeProvider.System);
        Assert.True(await reader.IsActiveAsync(session, CancellationToken.None));
        Assert.False(await reader.IsActiveAsync(session with { MembershipId = Guid.NewGuid() }, CancellationToken.None));

        var sink = new SignalSink([owner]);
        await using var services = CreateListenerServices(sink);
        var listener = services.GetServices<IHostedService>().Single();
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await sink.Ready.Task.WaitAsync(SignalTimeout);
            Assert.True(revoked.Revoke(RefreshSession.RevokeReasonLogout, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();

            var observed = await sink.Revocations.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout);
            Assert.Equal(revoked.Id, Assert.Single(observed));
            Assert.False(await reader.IsActiveAsync(session, CancellationToken.None));
            Assert.True(await reader.IsActiveAsync(session with { SessionId = stillActive.Id }, CancellationToken.None));
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SurveyRequestIntakeAndReviewReachOnlyTheAdminAfterCommit()
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName);
        var admin = new WebNotificationScope(order.AdminUserId, null, false, true);
        var owner = new WebNotificationScope(order.OwnerUserId, order.TenantId, false, false);
        var sink = new SignalSink([admin, owner, new WebNotificationScope(Guid.NewGuid(), null, false, true)]);
        await using var services = CreateListenerServices(sink);
        var listener = services.GetServices<IHostedService>().Single();
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await sink.Ready.Task.WaitAsync(SignalTimeout);
            await using var db = CreateContext(DatabaseName);
            var requestId = Guid.NewGuid();
            var requestNumber = $"REQ-{requestId:N}";
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO survey.survey_requests
                    (id, request_number, kind, tenant_code, tenant_name, survey_service_id, caller_scope, idempotency_key,
                     applicant_name, applicant_email, applicant_phone, farm_name, farm_address, approximate_area_ha, map_location)
                SELECT {requestId}, {requestNumber}, 'NEW_CUSTOMER', {requestNumber}, 'Realtime Test Tenant', survey_service_id,
                       'public:test', {requestNumber}, applicant_name, applicant_email, applicant_phone, farm_name,
                       farm_address, approximate_area_ha, map_location
                FROM survey.survey_requests WHERE id = {order.RequestId};

                INSERT INTO survey.request_quote_snapshots
                    (id, survey_request_id, business_policy_version_id, policy_fingerprint,
                     survey_service_revision_id, survey_service_revision_version, price_version_id, price_version_number,
                     price_per_pole, currency, deposit_policy_id, deposit_version_number, deposit_amount, evaluated_at, created_at)
                SELECT {Guid.NewGuid()}, {requestId}, business_policy_version_id, policy_fingerprint,
                       survey_service_revision_id, survey_service_revision_version, price_version_id, price_version_number,
                       price_per_pole, currency, deposit_policy_id, deposit_version_number, deposit_amount, evaluated_at, created_at
                FROM survey.order_commercial_snapshots WHERE survey_order_id = {order.OrderId};
                """);
            await AssertNoSurveyChangeAsync(sink);
            await transaction.CommitAsync();

            var expected = (admin, new SurveyRealtimeChange(SurveyRealtimeChange.Request, RequestId: requestId));
            Assert.Equal(expected, await sink.SurveyChanges.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));
            await SetUnderReviewAsync();
            Assert.Equal(expected, await sink.SurveyChanges.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout));
            await SetUnderReviewAsync();
            await AssertNoSurveyChangeAsync(sink);

            Task<int> SetUnderReviewAsync() => db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE survey.survey_requests SET status = 'UNDER_REVIEW' WHERE id = {requestId}
                """);
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ReassignmentRefreshesFormerManagerAndDeliversOrderOnlyToCurrentReaders()
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.AwaitingAppointment);
        await using var db = CreateContext(DatabaseName);
        var now = DateTimeOffset.UtcNow;
        var nextProfile = SystemManagerProfile.Create(order.AdminUserId, now);
        nextProfile.Activate(now, nextProfile.Version);
        db.Set<SystemManagerProfile>().Add(nextProfile);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO identity.user_roles (user_id, role_id)
            SELECT staff.id, role.id FROM identity.users staff CROSS JOIN identity.roles role
            WHERE staff.id IN ({order.ManagerUserId}, {order.AdminUserId}) AND role.code = 'SYSTEM_MANAGER'
            ON CONFLICT DO NOTHING
            """);

        var owner = new WebNotificationScope(order.OwnerUserId, order.TenantId, false, false);
        var previousManager = new WebNotificationScope(order.ManagerUserId, null, true, false);
        var nextManager = new WebNotificationScope(order.AdminUserId, null, true, false);
        var admin = new WebNotificationScope(order.AdminUserId, null, false, true);
        var sink = new SignalSink([owner, previousManager, nextManager, admin, owner with { TenantId = Guid.NewGuid() }]);
        await using var services = CreateListenerServices(sink);
        var listener = services.GetServices<IHostedService>().Single();
        await listener.StartAsync(CancellationToken.None);
        try
        {
            await sink.Ready.Task.WaitAsync(SignalTimeout);
            var actions = new V3OrderLifecycleActions(db, new TestExecutionContext(order.AdminUserId), TimeProvider.System);
            var operationId = Guid.NewGuid();
            var version = await GetOrderVersionAsync(DatabaseName, order.OrderId);
            Assert.True((await ReassignAsync()).IsSuccess);

            var refreshed = await sink.ManagerRefreshes.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout);
            Assert.Equal(previousManager.UserId, Assert.Single(refreshed));
            var expected = new SurveyRealtimeChange(SurveyRealtimeChange.Order, OrderId: order.OrderId, FarmId: order.FarmId);
            var expectedScopes = new HashSet<WebNotificationScope> { owner, nextManager, admin };
            while (expectedScopes.Count != 0)
            {
                var (scope, change) = await sink.SurveyChanges.Reader.ReadAsync().AsTask().WaitAsync(SignalTimeout);
                Assert.Equal(expected, change);
                Assert.True(expectedScopes.Remove(scope));
            }

            Assert.True((await ReassignAsync()).IsSuccess);
            await AssertNoSurveyChangeAsync(sink);
            Assert.False(sink.ManagerRefreshes.Reader.TryRead(out _));

            Task<Result<V3OrderManagerChangeView>> ReassignAsync() =>
                actions.AssignManagerAsync(order.OrderId, version, operationId, nextProfile.Id, "Realtime reassignment", CancellationToken.None);
        }
        finally
        {
            await listener.StopAsync(CancellationToken.None);
        }
    }

    private ServiceProvider CreateListenerServices(SignalSink sink)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AgriDrone"] = BuildConnectionString(DatabaseName)
        }).Build();

        return new ServiceCollection().AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IRealtimeSignalSink>(sink)
            .AddAgriDroneDatabase(configuration)
            .AddWebNotificationRealtime()
            .BuildServiceProvider();
    }

    private static async Task AssertNoNotificationAsync(SignalSink sink)
    {
        using var observation = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await sink.Changes.Reader.ReadAsync(observation.Token));
    }

    private static async Task AssertNoSurveyChangeAsync(SignalSink sink)
    {
        using var observation = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await sink.SurveyChanges.Reader.ReadAsync(observation.Token));
    }

    private sealed class SignalSink(WebNotificationScope[] scopes) : IRealtimeSignalSink
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<WebNotificationScope> Changes { get; } = Channel.CreateUnbounded<WebNotificationScope>();
        public Channel<IReadOnlySet<Guid>> Revocations { get; } = Channel.CreateUnbounded<IReadOnlySet<Guid>>();
        public Channel<(WebNotificationScope Scope, SurveyRealtimeChange Change)> SurveyChanges { get; } =
            Channel.CreateUnbounded<(WebNotificationScope, SurveyRealtimeChange)>();
        public Channel<IReadOnlySet<Guid>> ManagerRefreshes { get; } = Channel.CreateUnbounded<IReadOnlySet<Guid>>();

        public void SetAvailable(bool available)
        {
            if (available)
                Ready.TrySetResult();
        }

        public WebNotificationScope[] GetSubscribedScopes(IReadOnlySet<Guid>? userIds = null) =>
            scopes.Where(scope => userIds == null || userIds.Contains(scope.UserId)).ToArray();

        public void NotificationsChanged(WebNotificationScope scope) => Changes.Writer.TryWrite(scope);

        public void SessionsRevoked(IReadOnlySet<Guid> sessionIds) => Revocations.Writer.TryWrite(sessionIds);

        public void SurveyChanged(WebNotificationScope scope, SurveyRealtimeChange change) => SurveyChanges.Writer.TryWrite((scope, change));

        public void RefreshManagerStreams(IReadOnlySet<Guid> userIds)
        {
            if (userIds.Count != 0)
                ManagerRefreshes.Writer.TryWrite(userIds);
        }
    }
}
