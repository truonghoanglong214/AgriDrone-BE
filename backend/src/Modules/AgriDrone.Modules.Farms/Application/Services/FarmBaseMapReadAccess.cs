using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;

namespace AgriDrone.Modules.Farms.Application.Services;

internal sealed class FarmBaseMapReadAccess(
    IExecutionContext executionContext,
    IEffectiveAccessService effectiveAccess,
    ISystemManagerAccessService managerAccess,
    ISystemManagerOrderAssignmentQuery? orderAssignments = null)
{
    public async Task<(bool IsAllowed, bool CanReadDraft, IReadOnlyCollection<Guid> OtherManagerOrderIds)> CheckAsync(
        Guid tenantId, Guid farmId, CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return (false, false, []);
        }

        var manager = await managerAccess.ResolveFarmAccessAsync(farmId, cancellationToken);
        if (manager.IsAllowed && manager.TenantId == tenantId && manager.FarmId == farmId &&
            manager.ManagerProfileId is Guid managerProfileId)
        {
            var visibility = orderAssignments is null ? null : await orderAssignments.GetFarmOrderVisibilityAsync(
                tenantId, farmId, managerProfileId, cancellationToken);
            if (visibility is null || visibility.IsPrimaryManager)
            {
                return (true, true, visibility?.OtherManagerOrderIds ?? []);
            }
        }

        if (executionContext.TenantId != tenantId)
        {
            return (false, false, []);
        }

        var tenantAccess = await effectiveAccess.CheckFarmAsync(
            actorId, tenantId, farmId, FarmAccessLevel.Member, cancellationToken);
        return (tenantAccess.IsAllowed, false, []);
    }

    public static IQueryable<FarmBaseMapVersion> FilterUnpublishedMaps(
        IQueryable<FarmBaseMapVersion> versions,
        IReadOnlyCollection<Guid> otherManagerOrderIds) =>
        otherManagerOrderIds.Count == 0
            ? versions
            : versions.Where(version => version.PublishedAt != null ||
                !otherManagerOrderIds.Contains(version.SourceSurveyOrderId));
}
