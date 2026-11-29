using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Notifications;

internal sealed class WebNotificationStore(AgriDroneSchemaDbContext db) : IWebNotificationStore
{
    public async Task<List<WebNotificationItem>> ListAsync(
        WebNotificationScope scope, int limit, bool unreadOnly, WebNotificationPosition? after,
        CancellationToken cancellationToken)
    {
        var query = VisibleTo(scope);
        if (unreadOnly)
        {
            query = query.Where(notification => !notification.IsRead);
        }

        if (after is { } position)
        {
            query = query.Where(notification => EF.Functions.LessThan(
                ValueTuple.Create(notification.CreatedAt, notification.Id),
                ValueTuple.Create(position.CreatedAt, position.Id)));
        }

        var farms = db.Set<Farm>();
        var cases = V3Cases();
        var rows = await query
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Take(limit)
            .Select(notification => new
            {
                notification.Id,
                notification.Title,
                notification.Message,
                notification.CreatedAt,
                notification.IsRead,
                FarmName = farms.Where(farm => farm.Id == notification.FarmId &&
                        farm.TenantId == notification.TenantId && farm.DeletedAt == null)
                    .Select(farm => farm.Name).FirstOrDefault(),
                IsRelease = notification.NotificationType == Notification.SurveyV3Released,
                notification.EntityId,
                CaseOrderId = cases.Where(item => item.Id == notification.EntityId &&
                        item.TenantId == notification.TenantId && item.FarmId == notification.FarmId)
                    .Select(item => (Guid?)item.SurveyOrderId).FirstOrDefault(),
                CanOpenResult = farms.Any(farm => farm.Id == notification.FarmId &&
                        farm.TenantId == notification.TenantId && farm.Status == GeneralStatus.Active &&
                        farm.DeletedAt == null) &&
                    !cases.Any(item => item.SurveyOrderId == notification.EntityId &&
                        item.TenantId == notification.TenantId && item.FarmId == notification.FarmId &&
                        item.Status == QualityRefundStatus.Refunded)
            })
            .ToListAsync(cancellationToken);

        return rows.ConvertAll(row => new WebNotificationItem(
            row.Id, row.Title, row.Message, row.FarmName, row.CreatedAt.UtcDateTime, row.IsRead,
            row.IsRelease
                ? row.CanOpenResult && row.EntityId is Guid orderId
                    ? new WebNotificationTarget("SURVEY_RESULT", orderId)
                    : null
                : row.CaseOrderId is Guid caseOrderId && row.EntityId is Guid caseId
                    ? new WebNotificationTarget("QUALITY_REFUND", caseOrderId, caseId)
                    : null));
    }

    public Task<int> CountUnreadAsync(WebNotificationScope scope, CancellationToken cancellationToken) =>
        VisibleTo(scope).CountAsync(notification => !notification.IsRead, cancellationToken);

    public async Task<bool> MarkReadAsync(
        WebNotificationScope scope, Guid id, DateTimeOffset readAt, CancellationToken cancellationToken)
    {
        var visible = VisibleTo(scope).Where(notification => notification.Id == id);
        var updated = await MarkUnreadAsync(visible, readAt, cancellationToken);
        return updated > 0 || await visible.AnyAsync(notification => notification.IsRead, cancellationToken);
    }

    public async Task MarkAllReadAsync(WebNotificationScope scope, DateTimeOffset readAt, CancellationToken cancellationToken) =>
        // A single UPDATE keeps notifications created after its statement snapshot unread.
        await MarkUnreadAsync(VisibleTo(scope), readAt, cancellationToken);

    private static Task<int> MarkUnreadAsync(
        IQueryable<Notification> query, DateTimeOffset readAt, CancellationToken cancellationToken) =>
        query.Where(notification => !notification.IsRead)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(notification => notification.IsRead, true)
                .SetProperty(notification => notification.ReadAt, (DateTimeOffset?)readAt), cancellationToken);

    private IQueryable<Notification> VisibleTo(WebNotificationScope scope)
    {
        var notifications = db.Set<Notification>().AsNoTracking()
            .Where(notification => notification.UserId == scope.UserId);
        var cases = V3Cases();
        if (scope.TenantId is Guid tenantId)
        {
            var memberships = db.Set<TenantMembership>();
            return notifications.Where(notification => notification.TenantId == tenantId &&
                memberships.Any(membership => membership.TenantId == tenantId &&
                    membership.UserId == scope.UserId && membership.Role == TenantMemberRole.Owner &&
                    membership.Status == GeneralStatus.Active && membership.User.Status == UserStatus.Active &&
                    membership.User.DeletedAt == null && membership.Tenant.Status == GeneralStatus.Active &&
                    membership.Tenant.DeletedAt == null) &&
                ((notification.NotificationType == Notification.SurveyV3Released &&
                    notification.EntityType == Notification.SurveyOrderEntityType && notification.EntityId != null) ||
                 ((notification.NotificationType == Notification.QualityRefundDecided ||
                    notification.NotificationType == Notification.QualityRefundTransferred) &&
                    notification.EntityType == Notification.QualityRefundEntityType &&
                    cases.Any(item => item.Id == notification.EntityId && item.TenantId == tenantId &&
                        item.FarmId == notification.FarmId && item.ReportedBy == scope.UserId))));
        }

        var assignments = WebNotificationRecipients.CurrentManagerAssignments(db)
            .Where(assignment => assignment.SystemManagerProfile.UserId == scope.UserId);
        var adminIds = WebNotificationRecipients.ActiveUsersWithRole(db, SystemRoleCodes.SystemAdmin);
        return notifications.Where(notification => notification.EntityType == Notification.QualityRefundEntityType &&
            cases.Any(item => item.Id == notification.EntityId && item.TenantId == notification.TenantId &&
                item.FarmId == notification.FarmId) &&
            ((scope.IsSystemManager && notification.NotificationType == Notification.QualityRefundSubmitted &&
                assignments.Any(assignment => assignment.TenantId == notification.TenantId &&
                    assignment.FarmId == notification.FarmId)) ||
             (scope.IsSystemAdmin && notification.NotificationType == Notification.QualityRefundVerified &&
                adminIds.Contains(scope.UserId))));
    }

    private IQueryable<QualityRefundCase> V3Cases() =>
        db.Set<QualityRefundCase>().AsNoTracking().Where(item => item.V3PublicationId != null);
}
