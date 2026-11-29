using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.Roles;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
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

    public static IQueryable<FarmManagerAssignment> CurrentManagerAssignments(AgriDroneSchemaDbContext db)
    {
        var managerIds = ActiveUsersWithRole(db, SystemRoleCodes.SystemManager);
        var farms = db.Set<Farm>();
        return db.Set<FarmManagerAssignment>().AsNoTracking().Where(assignment =>
            assignment.EndedAt == null &&
            assignment.SystemManagerProfile.Status == SystemManagerProfileStatus.Active &&
            managerIds.Contains(assignment.SystemManagerProfile.UserId) &&
            farms.Any(farm => farm.Id == assignment.FarmId && farm.TenantId == assignment.TenantId &&
                farm.Status == GeneralStatus.Active && farm.DeletedAt == null));
    }
}
