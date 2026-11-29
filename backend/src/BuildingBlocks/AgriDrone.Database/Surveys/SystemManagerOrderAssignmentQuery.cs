using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SystemManagerOrderAssignmentQuery(AgriDroneSchemaDbContext db)
    : ISystemManagerOrderAssignmentQuery
{
    public Task<Guid?> FindAssignedManagerAsync(
        Guid farmId, SystemManagerOrderResource resource, CancellationToken cancellationToken)
    {
        var orders = db.Set<SurveyOrder>().AsNoTracking().Where(order => order.FarmId == farmId);
        orders = resource.Kind switch
        {
            SystemManagerOrderResourceKind.Order => orders.Where(order => order.Id == resource.Id),
            SystemManagerOrderResourceKind.Mission => orders.Where(order => db.Set<DroneMission>().Any(mission =>
                mission.Id == resource.Id && mission.SurveyOrderId == order.Id &&
                mission.TenantId == order.TenantId && mission.FarmId == order.FarmId)),
            SystemManagerOrderResourceKind.MapDraft => orders.Where(order => db.Set<FarmBaseMapVersion>().Any(draft =>
                draft.Id == resource.Id && draft.SourceSurveyOrderId == order.Id &&
                draft.TenantId == order.TenantId && draft.FarmId == order.FarmId)),
            _ => orders.Where(_ => false)
        };
        return orders.Select(order => order.AssignedSystemManagerProfileId).SingleOrDefaultAsync(cancellationToken);
    }
}
