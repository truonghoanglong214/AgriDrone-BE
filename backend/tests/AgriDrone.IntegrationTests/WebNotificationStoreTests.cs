using AgriDrone.Database.Notifications;
using AgriDrone.Database.Surveys;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class WebNotificationStoreTests() : V303H2IntegrationTestBase("web_notice")
{
    [Fact]
    public async Task OwnerFeedKeepsTiedPagesAndReadStateIsolatedAcrossRequests()
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName);
        var time = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
        var first = Notification.ForV3SurveyRelease(order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, time);
        var second = Notification.ForV3SurveyRelease(order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, time);
        var other = Notification.ForV3SurveyRelease(order.ManagerUserId, order.TenantId, order.FarmId, order.OrderId, time);
        var newItem = Notification.ForV3SurveyRelease(order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, time.AddMinutes(1));

        await using var db = CreateContext(DatabaseName);
        await db.Set<Notification>().Where(item => item.LifecycleEventKey != null).ExecuteDeleteAsync();
        db.Set<Notification>().AddRange(first, second, other);
        await db.SaveChangesAsync();

        var scope = new WebNotificationScope(order.OwnerUserId, order.TenantId, false, false);
        var store = new WebNotificationStore(db);
        var inbox = new WebNotificationInbox(store, TimeProvider.System);
        var page1 = await inbox.ListAsync(scope, 1, true, null, CancellationToken.None);
        Assert.True(page1.IsSuccess);
        Assert.NotNull(page1.Value.NextCursor);
        var page2 = await inbox.ListAsync(scope, 1, true, page1.Value.NextCursor, CancellationToken.None);
        Assert.True(page2.IsSuccess);
        Assert.Null(page2.Value.NextCursor);

        var expected = new[] { first.Id, second.Id }.OrderDescending();
        var actual = page1.Value.Items.Concat(page2.Value.Items).Select(item => item.Id);
        Assert.Equal(expected, actual);
        Assert.Equal(2, await store.CountUnreadAsync(scope, CancellationToken.None));

        var differentTenant = scope with { TenantId = Guid.NewGuid() };
        Assert.False(await store.MarkReadAsync(differentTenant, first.Id, time, CancellationToken.None));
        Assert.False(await store.MarkReadAsync(scope, other.Id, time, CancellationToken.None));

        var originalReadAt = time.AddMinutes(2);
        Assert.True(await store.MarkReadAsync(scope, first.Id, originalReadAt, CancellationToken.None));
        Assert.True(await store.MarkReadAsync(scope, first.Id, time.AddMinutes(3), CancellationToken.None));

        await using var writer = CreateContext(DatabaseName);
        await using (var transaction = await writer.Database.BeginTransactionAsync())
        {
            writer.Set<Notification>().Add(newItem);
            await writer.SaveChangesAsync();
            await store.MarkAllReadAsync(scope, time.AddMinutes(4), CancellationToken.None);
            await transaction.CommitAsync();
        }

        await using var fresh = CreateContext(DatabaseName);
        var freshStore = new WebNotificationStore(fresh);
        var remaining = await freshStore.ListAsync(scope, 20, true, null, CancellationToken.None);
        Assert.Equal(newItem.Id, Assert.Single(remaining).Id);
        Assert.Equal(1, await freshStore.CountUnreadAsync(scope, CancellationToken.None));
        var records = await fresh.Set<Notification>().ToDictionaryAsync(item => item.Id);
        Assert.Equal(originalReadAt, records[first.Id].ReadAt);
        Assert.True(records[second.Id].IsRead);
        Assert.False(records[other.Id].IsRead);
    }

    [Fact]
    public async Task ExplicitOrderManagerTakesPrecedenceOverThePrimaryFarmManager()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.AwaitingAppointment);
        await using var db = CreateContext(DatabaseName);
        var time = DateTimeOffset.UtcNow;
        var assignedManager = SystemManagerProfile.Create(seeded.AdminUserId, time);
        assignedManager.Activate(time, assignedManager.Version);
        db.Set<SystemManagerProfile>().Add(assignedManager);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO identity.user_roles (user_id, role_id)
            SELECT staff.id, role.id
            FROM identity.users staff CROSS JOIN identity.roles role
            WHERE staff.id IN ({seeded.ManagerUserId}, {seeded.AdminUserId}) AND role.code = 'SYSTEM_MANAGER'
            ON CONFLICT DO NOTHING
            """);
        await db.Set<Notification>().Where(item => item.LifecycleEventKey != null).ExecuteDeleteAsync();

        var recipients = WebNotificationRecipients.CurrentOrderManagerUserIds(
            db, seeded.OrderId, seeded.TenantId, seeded.FarmId);
        Assert.Equal(seeded.ManagerUserId, await recipients.SingleAsync());

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT notification.publish_order_notice({seeded.OrderId}, 'SURVEY_REFLIGHT_REQUIRED', 'test-reflight',
                ARRAY['MANAGER'], 'Flight failed', 'Needs review', {time});
            SELECT notification.publish_order_notice({seeded.OrderId}, 'SURVEY_CANCELLATION_DECISION_REQUIRED', 'test-admin',
                ARRAY['ADMIN'], 'Decision required', 'Needs review', {time});
            """);

        var store = new WebNotificationStore(db);
        var primaryScope = new WebNotificationScope(seeded.ManagerUserId, null, true, false);
        var assignedScope = new WebNotificationScope(seeded.AdminUserId, null, true, false);
        var adminScope = new WebNotificationScope(seeded.AdminUserId, null, false, true);

        Assert.Equal(1, await store.CountUnreadAsync(primaryScope, CancellationToken.None));
        var oldNotice = Assert.Single(await store.ListAsync(primaryScope, 20, false, null, CancellationToken.None));
        Assert.Equal("SURVEY_ORDER", oldNotice.Target?.Type);
        Assert.Equal(seeded.OrderId, oldNotice.Target?.OrderId);
        Assert.Equal(0, await store.CountUnreadAsync(assignedScope, CancellationToken.None));
        Assert.Equal(1, await store.CountUnreadAsync(adminScope, CancellationToken.None));

        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var actions = new V3OrderLifecycleActions(db, new TestExecutionContext(seeded.AdminUserId), TimeProvider.System);
        var operationId = Guid.NewGuid();
        var change = await actions.AssignManagerAsync(seeded.OrderId, orderVersion, operationId,
            assignedManager.Id, "Manager reassigned", CancellationToken.None);
        Assert.True(change.IsSuccess);
        var replay = await actions.AssignManagerAsync(seeded.OrderId, orderVersion, operationId,
            assignedManager.Id, "Manager reassigned", CancellationToken.None);
        Assert.True(replay.IsSuccess);

        Assert.Equal(seeded.AdminUserId, await recipients.SingleAsync());
        Assert.Equal(0, await store.CountUnreadAsync(primaryScope, CancellationToken.None));
        Assert.False(await store.MarkReadAsync(primaryScope, oldNotice.Id, time, CancellationToken.None));
        Assert.Equal(1, await store.CountUnreadAsync(assignedScope, CancellationToken.None));
        var assignedNotification = Assert.Single(await store.ListAsync(assignedScope, 20, false, null, CancellationToken.None));
        Assert.True(await store.MarkReadAsync(assignedScope, assignedNotification.Id, time.AddMinutes(2), CancellationToken.None));
        Assert.Equal(0, await store.CountUnreadAsync(assignedScope, CancellationToken.None));
        Assert.Null(Assert.Single(await store.ListAsync(adminScope, 20, false, null, CancellationToken.None)).Target);
        await store.MarkAllReadAsync(adminScope, time.AddMinutes(3), CancellationToken.None);
        Assert.Equal(0, await store.CountUnreadAsync(adminScope, CancellationToken.None));
    }

    [Fact]
    public async Task PublicRequestNoticeUsesTheQuoteTransactionAndRequestId()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        await using var db = CreateContext(DatabaseName);
        var store = new WebNotificationStore(db);
        var scope = new WebNotificationScope(seeded.AdminUserId, null, false, true);
        var requestId = Guid.NewGuid();
        var requestNumber = $"REQ-{requestId:N}";
        var quoteId = Guid.NewGuid();

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await RecordRequestAsync();
            Assert.Equal(1, await store.CountUnreadAsync(scope, CancellationToken.None));
            await transaction.RollbackAsync();
        }
        Assert.Equal(0, await store.CountUnreadAsync(scope, CancellationToken.None));

        await RecordRequestAsync();
        await RecordRequestAsync();
        var notice = Assert.Single(await store.ListAsync(scope, 20, true, null, CancellationToken.None));
        Assert.Equal("Test Farm", notice.FarmName);
        Assert.Equal("SURVEY_REQUEST", notice.Target?.Type);
        Assert.Equal(requestId, notice.Target?.RequestId);
        Assert.Null(notice.Target?.OrderId);

        Task<int> RecordRequestAsync() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO survey.survey_requests
                (id, request_number, kind, tenant_code, tenant_name, survey_service_id, caller_scope, idempotency_key,
                 applicant_name, applicant_email, applicant_phone, farm_name, farm_address, approximate_area_ha, map_location)
            SELECT {requestId}, {requestNumber}, 'NEW_CUSTOMER', {requestNumber}, 'Test Public Tenant', survey_service_id,
                   'public:test', {requestNumber}, applicant_name, applicant_email, applicant_phone,
                   farm_name, farm_address, approximate_area_ha, map_location
            FROM survey.survey_requests WHERE id = {seeded.RequestId}
            ON CONFLICT (caller_scope, idempotency_key) DO NOTHING;

            INSERT INTO survey.request_quote_snapshots
                (id, survey_request_id, business_policy_version_id, policy_fingerprint,
                 survey_service_revision_id, survey_service_revision_version, price_version_id, price_version_number,
                 price_per_pole, currency, deposit_policy_id, deposit_version_number, deposit_amount, evaluated_at, created_at)
            SELECT {quoteId}, {requestId}, business_policy_version_id, policy_fingerprint,
                   survey_service_revision_id, survey_service_revision_version, price_version_id, price_version_number,
                   price_per_pole, currency, deposit_policy_id, deposit_version_number, deposit_amount, evaluated_at, created_at
            FROM survey.order_commercial_snapshots WHERE survey_order_id = {seeded.OrderId}
            ON CONFLICT (survey_request_id) DO NOTHING;
            """);
    }
}
