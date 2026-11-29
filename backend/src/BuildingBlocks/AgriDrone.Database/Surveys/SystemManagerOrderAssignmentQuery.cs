using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SystemManagerOrderAssignmentQuery(AgriDroneSchemaDbContext db)
    : ISystemManagerOrderAssignmentQuery
{
    public async Task<SystemManagerOrderAssignment?> FindOrderAssignmentAsync(
        Guid tenantId, Guid farmId, SystemManagerOrderResource resource, CancellationToken cancellationToken)
    {
        var orders = db.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.TenantId == tenantId && order.FarmId == farmId);
        if (resource.Kind == SystemManagerOrderResourceKind.BoundaryMission)
        {
            var mission = db.Set<DroneMission>().AsNoTracking().Where(m =>
                m.Id == resource.Id && m.FarmId == farmId && m.TenantId == tenantId);
            if (resource.ExpectedOrderId is Guid expectedOrderId)
            {
                mission = mission.Where(m => m.SurveyOrderId == expectedOrderId);
            }

            return await mission.Select(m => new SystemManagerOrderAssignment(orders
                .Where(order => order.Id == m.SurveyOrderId)
                .Select(order => order.AssignedSystemManagerProfileId)
                .FirstOrDefault())).SingleOrDefaultAsync(cancellationToken);
        }

        orders = resource.Kind switch
        {
            SystemManagerOrderResourceKind.Order => orders.Where(order => order.Id == resource.Id),
            SystemManagerOrderResourceKind.Mission => orders.Where(order => db.Set<DroneMission>().Any(mission =>
                mission.Id == resource.Id && mission.SurveyOrderId == order.Id &&
                mission.TenantId == order.TenantId && mission.FarmId == order.FarmId)),
            SystemManagerOrderResourceKind.MapDraft => orders.Where(order => db.Set<FarmBaseMapVersion>().Any(draft =>
                draft.Id == resource.Id && draft.SourceSurveyOrderId == order.Id &&
                draft.TenantId == order.TenantId && draft.FarmId == order.FarmId)),
            SystemManagerOrderResourceKind.Observation => orders.Where(order =>
                db.Set<MissionPlantObservation>().Any(obs =>
                    obs.Id == resource.Id && obs.FarmId == farmId &&
                    db.Set<DroneMission>().Any(mission =>
                        mission.Id == obs.MissionId && mission.SurveyOrderId == order.Id &&
                        mission.TenantId == order.TenantId && mission.FarmId == order.FarmId))),
            _ => orders.Where(_ => false)
        };
        return await orders.Select(order => new SystemManagerOrderAssignment(order.AssignedSystemManagerProfileId))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public Task<bool> HasAssignedOrderOnFarmAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>().AsNoTracking().AnyAsync(
            order => order.TenantId == tenantId && order.FarmId == farmId &&
                order.AssignedSystemManagerProfileId == managerProfileId,
            cancellationToken);

    public Task<bool> HasAssignedMissionDroneAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, Guid droneId, CancellationToken cancellationToken) =>
        db.Set<DroneMission>().AsNoTracking().AnyAsync(mission =>
            mission.TenantId == tenantId && mission.FarmId == farmId && mission.DroneId == droneId &&
            db.Set<SurveyOrder>().Any(order => order.Id == mission.SurveyOrderId &&
                order.TenantId == tenantId && order.FarmId == farmId &&
                order.AssignedSystemManagerProfileId == managerProfileId),
            cancellationToken);

    public async Task<SystemManagerFarmOrderVisibility> GetFarmOrderVisibilityAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, CancellationToken cancellationToken)
    {
        var isPrimary = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.farm_manager_assignments a
            WHERE a.tenant_id = {tenantId} AND a.farm_id = {farmId}
              AND a.system_manager_profile_id = {managerProfileId} AND a.ended_at IS NULL
            LIMIT 1
            """).AnyAsync(cancellationToken);

        var orderIds = await db.Set<SurveyOrder>()
            .AsNoTracking()
            .Where(order => order.TenantId == tenantId && order.FarmId == farmId &&
                order.AssignedSystemManagerProfileId != null &&
                (order.AssignedSystemManagerProfileId != managerProfileId) == isPrimary)
            .Select(order => order.Id)
            .ToArrayAsync(cancellationToken);

        return isPrimary
            ? new SystemManagerFarmOrderVisibility(true, [], orderIds)
            : new SystemManagerFarmOrderVisibility(false, orderIds, []);
    }
}
