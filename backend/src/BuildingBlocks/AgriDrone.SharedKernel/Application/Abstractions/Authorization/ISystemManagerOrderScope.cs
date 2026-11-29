namespace AgriDrone.SharedKernel.Application.Abstractions.Authorization;

public enum SystemManagerOrderResourceKind
{
    Order,
    Mission,
    MapDraft,
    Observation,
    BoundaryMission
}

public sealed record SystemManagerOrderResource(
    SystemManagerOrderResourceKind Kind,
    Guid Id,
    Guid? ExpectedOrderId = null);

public interface ISystemManagerOrderScope
{
    SystemManagerOrderResource? GetResource();
}

public interface ISystemManagerOrderAssignmentQuery
{
    Task<SystemManagerOrderAssignment?> FindOrderAssignmentAsync(
        Guid tenantId, Guid farmId, SystemManagerOrderResource resource, CancellationToken cancellationToken);

    Task<bool> HasAssignedOrderOnFarmAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, CancellationToken cancellationToken);

    Task<bool> HasAssignedMissionDroneAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, Guid droneId, CancellationToken cancellationToken);

    Task<SystemManagerFarmOrderVisibility> GetFarmOrderVisibilityAsync(
        Guid tenantId, Guid farmId, Guid managerProfileId, CancellationToken cancellationToken);
}

public sealed record SystemManagerOrderAssignment(Guid? ManagerProfileId);

public sealed record SystemManagerFarmOrderVisibility(
    bool IsPrimaryManager,
    IReadOnlyCollection<Guid> AssignedOrderIds,
    IReadOnlyCollection<Guid> OtherManagerOrderIds);
