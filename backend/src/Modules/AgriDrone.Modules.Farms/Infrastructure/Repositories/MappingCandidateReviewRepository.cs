using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Infrastructure.Repositories;

internal sealed class MappingCandidateReviewRepository(FarmsDbContext dbContext) : IMappingCandidateReviewRepository
{
    public async Task<bool> LockFarmAsync(Guid tenantId, Guid farmId, CancellationToken cancellationToken) =>
        await dbContext.LockFarmForMappingReviewAsync(tenantId, farmId, cancellationToken) is not null;

    public Task<FarmBaseMapVersion?> FindMapAsync(
        Guid tenantId, Guid farmId, Guid versionId, bool trackChanges, CancellationToken cancellationToken)
    {
        var maps = FindMaps(tenantId, farmId, versionId);
        return (trackChanges ? maps : maps.AsNoTracking()).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<bool> IsMapInternallyApprovedAsync(
        Guid tenantId, Guid farmId, Guid versionId, CancellationToken cancellationToken) =>
        FindMaps(tenantId, farmId, versionId)
            .AnyAsync(map => map.Status == FarmBaseMapStatus.InternalApproved, cancellationToken);

    public Task<MappingCandidateBatch?> FindBatchAsync(
        Guid tenantId, Guid farmId, Guid versionId, bool includeCandidates, CancellationToken cancellationToken)
    {
        var batches = dbContext.MappingCandidateBatches.Where(batch =>
            batch.FarmBaseMapVersionId == versionId && batch.FarmId == farmId && batch.TenantId == tenantId);

        return (includeCandidates ? batches.Include(batch => batch.Candidates) : batches)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public Task<MappingCandidate?> FindCandidateAsync(
        Guid batchId, Guid candidateId, CancellationToken cancellationToken) =>
        dbContext.MappingCandidates.SingleOrDefaultAsync(
            candidate => candidate.BatchId == batchId && candidate.CandidateId == candidateId,
            cancellationToken);

    public void AddCandidate(MappingCandidate candidate) =>
        dbContext.MappingCandidates.Add(candidate);

    public void DiscardTrackedChanges() => dbContext.ChangeTracker.Clear();

    private IQueryable<FarmBaseMapVersion> FindMaps(Guid tenantId, Guid farmId, Guid versionId) =>
        dbContext.FarmBaseMapVersions.Where(map =>
            map.Id == versionId && map.FarmId == farmId && map.TenantId == tenantId);
}
