using AgriDrone.IntegrationContracts.Farms;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;

namespace AgriDrone.Modules.Identity.Infrastructure.Authorization;

internal sealed class SystemManagerAccessService(
    IExecutionContext executionContext,
    IFarmAssignmentReferenceQuery farmReferenceQuery,
    ISystemManagerProfileRepository profileRepository,
    IFarmManagerAssignmentRepository assignmentRepository,
    IUserRepository userRepository,
    TimeProvider timeProvider,
    ISystemManagerOrderScope? orderScope = null,
    ISystemManagerOrderAssignmentQuery? orderAssignments = null) : ISystemManagerAccessService
{
    public Task<SystemManagerFarmAccess> ResolveOrderAccessAsync(
        Guid farmId, Guid orderId, CancellationToken cancellationToken = default) =>
        ResolveAsync(farmId, new SystemManagerOrderResource(SystemManagerOrderResourceKind.Order, orderId), false, cancellationToken);

    public Task<SystemManagerFarmAccess> ResolveBoundaryAccessAsync(
        Guid farmId, Guid? orderId, Guid? missionId, CancellationToken cancellationToken = default)
    {
        if (missionId is Guid id)
        {
            return ResolveAsync(farmId,
                new SystemManagerOrderResource(SystemManagerOrderResourceKind.BoundaryMission, id, orderId),
                false, cancellationToken);
        }

        return orderId is Guid surveyOrderId
            ? ResolveOrderAccessAsync(farmId, surveyOrderId, cancellationToken)
            : ResolvePrimaryFarmAccessAsync(farmId, cancellationToken);
    }

    public Task<SystemManagerFarmAccess> ResolveAnyFarmOrderOrPrimaryAccessAsync(
        Guid farmId, CancellationToken cancellationToken = default) =>
        ResolveAsync(farmId, null, true, cancellationToken);

    public Task<SystemManagerFarmAccess> ResolveFarmAccessAsync(
        Guid farmId, CancellationToken cancellationToken = default) =>
        ResolveAsync(farmId, orderScope?.GetResource(), false, cancellationToken);

    public Task<SystemManagerFarmAccess> ResolvePrimaryFarmAccessAsync(
        Guid farmId, CancellationToken cancellationToken = default) =>
        ResolveAsync(farmId, null, false, cancellationToken);

    private async Task<SystemManagerFarmAccess> ResolveAsync(
        Guid farmId, SystemManagerOrderResource? resource, bool allowAnyAssignedOrder, CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return SystemManagerFarmAccess.Denied("An authenticated system actor is required.");
        }

        var farm = await farmReferenceQuery.GetActiveFarmAsync(
            farmId,
            cancellationToken);
        if (farm is null)
        {
            return SystemManagerFarmAccess.Denied("The Farm is not active or does not exist.");
        }

        var profile = await profileRepository.GetByUserIdAsync(
            actorId,
            cancellationToken);
        var user = await userRepository.GetByIdAsync(actorId, cancellationToken);
        if (profile is null ||
            user?.Status != UserStatus.Active ||
            !profile.CanOperate(timeProvider.GetUtcNow()))
        {
            return SystemManagerFarmAccess.Denied(
                "The SystemManager profile is not active.");
        }

        if (resource is not null)
        {
            var orderAssignment = orderAssignments is null ? null :
                await orderAssignments.FindOrderAssignmentAsync(farm.TenantId, farmId, resource, cancellationToken);
            if (orderAssignment?.ManagerProfileId is Guid assignedManagerId)
            {
                return assignedManagerId == profile.Id
                    ? SystemManagerFarmAccess.Allowed(farm.TenantId, farm.FarmId, profile.Id)
                    : SystemManagerFarmAccess.Denied("The SystemManager is not assigned to this survey order.");
            }

            if (orderAssignment is null &&
                resource.Kind is SystemManagerOrderResourceKind.Order or SystemManagerOrderResourceKind.BoundaryMission)
            {
                return SystemManagerFarmAccess.Denied("The survey resource does not match this Farm and order.");
            }
        }

        var assignment = await assignmentRepository.GetActiveByFarmIdAsync(
            farmId,
            cancellationToken);
        var isPrimaryManager = assignment is not null &&
            assignment.SystemManagerProfileId == profile.Id &&
            assignment.TenantId == farm.TenantId;

        if (isPrimaryManager ||
            (allowAnyAssignedOrder && orderAssignments is not null &&
             await orderAssignments.HasAssignedOrderOnFarmAsync(farm.TenantId, farmId, profile.Id, cancellationToken)))
        {
            return SystemManagerFarmAccess.Allowed(
                farm.TenantId,
                farm.FarmId,
                profile.Id);
        }

        return SystemManagerFarmAccess.Denied(
            "The SystemManager is not the active primary manager for this Farm.");
    }
}
