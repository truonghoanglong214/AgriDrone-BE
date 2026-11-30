using AgriDrone.Modules.Identity.Domain.RefreshSessions;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Notifications;

internal sealed class RealtimeSessionReader(AgriDroneSchemaDbContext db, TimeProvider clock) : IRealtimeSessionReader
{
    public Task<bool> IsActiveAsync(RealtimeSessionScope scope, CancellationToken cancellationToken)
    {
        var notifications = scope.Notifications;
        var now = clock.GetUtcNow();
        var sessions = db.Set<RefreshSession>().AsNoTracking().Where(session =>
            session.Id == scope.SessionId && session.UserId == notifications.UserId &&
            session.TenantId == notifications.TenantId && session.TenantMembershipId == scope.MembershipId &&
            session.RevokedAt == null && session.AbsoluteExpiresAt > now &&
            session.User.Status == UserStatus.Active && session.User.DeletedAt == null &&
            session.AuthenticationVersion == session.User.AuthenticationVersion &&
            session.Tokens.Any(token => token.UsedAt == null && token.ExpiresAt > now));

        if (notifications.TenantId.HasValue)
        {
            return sessions.AnyAsync(session =>
                session.TenantMembership != null && session.TenantMembership.Role == TenantMemberRole.Owner &&
                session.TenantMembership.Status == GeneralStatus.Active &&
                session.TenantMembership.Tenant.Status == GeneralStatus.Active &&
                session.TenantMembership.Tenant.DeletedAt == null, cancellationToken);
        }

        var managers = WebNotificationRecipients.ActiveUsersWithRole(db, SystemRoleCodes.SystemManager);
        var admins = WebNotificationRecipients.ActiveUsersWithRole(db, SystemRoleCodes.SystemAdmin);
        return sessions.AnyAsync(session =>
            (notifications.IsSystemManager || notifications.IsSystemAdmin) &&
            (!notifications.IsSystemManager || managers.Contains(session.UserId)) &&
            (!notifications.IsSystemAdmin || admins.Contains(session.UserId)), cancellationToken);
    }

    public async Task<HashSet<Guid>> FindRevokedIdsAsync(Guid[] sessionIds, CancellationToken cancellationToken) =>
        (await db.Set<RefreshSession>().AsNoTracking()
            .Where(session => sessionIds.Contains(session.Id) && session.RevokedAt != null)
            .Select(session => session.Id).ToListAsync(cancellationToken)).ToHashSet();
}
