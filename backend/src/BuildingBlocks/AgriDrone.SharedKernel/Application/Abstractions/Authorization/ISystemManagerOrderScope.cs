namespace AgriDrone.SharedKernel.Application.Abstractions.Authorization;

public enum SystemManagerOrderResourceKind
{
    Order,
    Mission,
    MapDraft
}

public sealed record SystemManagerOrderResource(SystemManagerOrderResourceKind Kind, Guid Id);

public interface ISystemManagerOrderScope
{
    SystemManagerOrderResource? GetResource();
}

public interface ISystemManagerOrderAssignmentQuery
{
    Task<Guid?> FindAssignedManagerAsync(
        Guid farmId, SystemManagerOrderResource resource, CancellationToken cancellationToken);
}
