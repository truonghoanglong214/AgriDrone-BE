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

    public static IQueryable<Guid> CurrentOrderManagerUserIds(
        AgriDroneSchemaDbContext db, Guid orderId, Guid tenantId, Guid farmId)
    {
        var profiles = ActiveManagerProfiles(db);
        var activeFarms = ActiveFarms(db);
        var primaryAssignments = ActivePrimaryAssignments(db);
        var orders = db.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.Id == orderId && order.TenantId == tenantId && order.FarmId == farmId &&
                activeFarms.Any(farm => farm.Id == order.FarmId && farm.TenantId == order.TenantId));

        return profiles
            .Where(profile => orders.Any(order =>
                order.AssignedSystemManagerProfileId == profile.Id ||
                (order.AssignedSystemManagerProfileId == null &&
                    primaryAssignments.Any(assignment =>
                        assignment.TenantId == order.TenantId &&
                        assignment.FarmId == order.FarmId &&
                        assignment.SystemManagerProfileId == profile.Id))))
            .Select(profile => profile.UserId)
            .Distinct();
    }

    public static IQueryable<SurveyOrder> ManagedActiveOrdersForUser(
        AgriDroneSchemaDbContext db, Guid userId)
    {
        var userProfiles = ActiveManagerProfiles(db)
            .Where(profile => profile.UserId == userId);
        var activeFarms = ActiveFarms(db);
        var primaryAssignments = ActivePrimaryAssignments(db);

        return db.Set<SurveyOrder>().AsNoTracking()
            .Where(order =>
                activeFarms.Any(farm => farm.Id == order.FarmId && farm.TenantId == order.TenantId) &&
                userProfiles.Any(profile =>
                    order.AssignedSystemManagerProfileId == profile.Id ||
                    (order.AssignedSystemManagerProfileId == null &&
                        primaryAssignments.Any(assignment =>
                            assignment.TenantId == order.TenantId &&
                            assignment.FarmId == order.FarmId &&
                            assignment.SystemManagerProfileId == profile.Id))));
    }

    private static IQueryable<SystemManagerProfile> ActiveManagerProfiles(AgriDroneSchemaDbContext db)
    {
        var managerIds = ActiveUsersWithRole(db, SystemRoleCodes.SystemManager);
        return db.Set<SystemManagerProfile>().AsNoTracking().Where(profile =>
            profile.Status == SystemManagerProfileStatus.Active && managerIds.Contains(profile.UserId));
    }

    private static IQueryable<Farm> ActiveFarms(AgriDroneSchemaDbContext db) =>
        db.Set<Farm>().AsNoTracking()
            .Where(farm => farm.Status == GeneralStatus.Active && farm.DeletedAt == null);

    private static IQueryable<FarmManagerAssignment> ActivePrimaryAssignments(AgriDroneSchemaDbContext db) =>
        db.Set<FarmManagerAssignment>().AsNoTracking()
            .Where(assignment => assignment.EndedAt == null);
}
