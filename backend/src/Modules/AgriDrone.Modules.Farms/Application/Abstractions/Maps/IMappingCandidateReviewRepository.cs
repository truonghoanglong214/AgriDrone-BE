using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;

namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IMappingCandidateReviewRepository
{
    Task<bool> LockFarmAsync(Guid tenantId, Guid farmId, CancellationToken cancellationToken);

    Task<FarmBaseMapVersion?> FindMapAsync(
        Guid tenantId, Guid farmId, Guid versionId, bool trackChanges, CancellationToken cancellationToken);

    Task<bool> IsMapInternallyApprovedAsync(
        Guid tenantId, Guid farmId, Guid versionId, CancellationToken cancellationToken);

    Task<MappingCandidateBatch?> FindBatchAsync(
        Guid tenantId, Guid farmId, Guid versionId, bool includeCandidates, CancellationToken cancellationToken);

    Task<MappingCandidate?> FindCandidateAsync(Guid batchId, Guid candidateId, CancellationToken cancellationToken);

    void AddCandidate(MappingCandidate candidate);

    void DiscardTrackedChanges();
}
