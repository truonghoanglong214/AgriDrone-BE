using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.Roles;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Notifications;

internal static class WebNotificationRecipients
{
    public static IQueryable<Guid> ActiveUsersWithRole(AgriDroneSchemaDbContext db, string roleCode) =>
        db.Set<UserRole>().AsNoTracking()
            .Where(role => role.Role.Code == roleCode &&
                role.User.Status == UserStatus.Active && role.User.DeletedAt == null)
            .Select(role => role.UserId);

    public static IQueryable<OrderManagerRecipient> CurrentOrderManagers(AgriDroneSchemaDbContext db)
    {
        var managerIds = ActiveUsersWithRole(db, SystemRoleCodes.SystemManager);
        var profiles = db.Set<SystemManagerProfile>().AsNoTracking().Where(profile =>
            profile.Status == SystemManagerProfileStatus.Active && managerIds.Contains(profile.UserId));
        var primaryAssignments = db.Set<FarmManagerAssignment>().AsNoTracking()
            .Where(assignment => assignment.EndedAt == null);
        var activeFarms = db.Set<Farm>().AsNoTracking()
            .Where(farm => farm.Status == GeneralStatus.Active && farm.DeletedAt == null);

        return from order in db.Set<SurveyOrder>().AsNoTracking()
               join farm in activeFarms on new { order.TenantId, order.FarmId }
                   equals new { farm.TenantId, FarmId = farm.Id }
               from profile in profiles
               where order.AssignedSystemManagerProfileId == profile.Id ||
                   (order.AssignedSystemManagerProfileId == null && primaryAssignments.Any(assignment =>
                       assignment.TenantId == order.TenantId && assignment.FarmId == order.FarmId &&
                       assignment.SystemManagerProfileId == profile.Id))
               select new OrderManagerRecipient(order.Id, order.TenantId, order.FarmId, profile.UserId);
    }

    internal sealed record OrderManagerRecipient(Guid OrderId, Guid TenantId, Guid FarmId, Guid UserId);
}
