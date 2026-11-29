using AgriDrone.Database.Notifications;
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
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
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

        var recipients = WebNotificationRecipients.CurrentOrderManagers(db)
            .Where(manager => manager.OrderId == seeded.OrderId)
            .Select(manager => manager.UserId);
        Assert.Equal(seeded.ManagerUserId, await recipients.SingleAsync());

        var order = await db.Set<SurveyOrder>().SingleAsync(item => item.Id == seeded.OrderId);
        order.AssignManager(assignedManager.Id);
        await db.SaveChangesAsync();

        Assert.Equal(seeded.AdminUserId, await recipients.SingleAsync());
    }
}
