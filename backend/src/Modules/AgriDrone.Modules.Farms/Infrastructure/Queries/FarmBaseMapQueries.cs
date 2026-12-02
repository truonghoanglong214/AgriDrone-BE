using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;

using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Infrastructure.Queries;

internal sealed class FarmBaseMapQueries(FarmsDbContext dbContext) : IFarmBaseMapQueries
{
    public Task<Farm?> FindFarmAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Farms.AsNoTracking().SingleOrDefaultAsync(f => f.Id == farmId, cancellationToken);

    public Task<FarmBaseMapVersion?> FindVersionAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken) =>
        dbContext.FarmBaseMapVersions.AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == versionId && v.FarmId == farmId, cancellationToken);

    public Task<List<FarmBaseMapVersion>> ListVersionsAsync(
        Guid farmId, IReadOnlyCollection<Guid> excludedOrderIds, bool includeDraft, bool newestFirst,
        CancellationToken cancellationToken)
    {
        var versions = VisibleVersions(farmId, excludedOrderIds);
        if (!includeDraft)
        {
            versions = versions.Where(v => v.Status != FarmBaseMapStatus.Draft);
        }

        return (newestFirst
            ? versions.OrderByDescending(v => v.VersionNumber)
            : versions.OrderBy(v => v.VersionNumber)).ToListAsync(cancellationToken);
    }

    public Task<FarmBaseMapVersion?> FindVisibleVersionAsync(
        Guid farmId, Guid versionId, IReadOnlyCollection<Guid> excludedOrderIds, CancellationToken cancellationToken) =>
        VisibleVersions(farmId, excludedOrderIds).FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken);

    public Task<bool> HasNonDraftVersionByIdsAsync(
        Guid farmId, Guid from, Guid to, CancellationToken cancellationToken) =>
        dbContext.FarmBaseMapVersions.AsNoTracking()
            .AnyAsync(v => v.FarmId == farmId && v.Status != FarmBaseMapStatus.Draft &&
                           (v.Id == from || v.Id == to), cancellationToken);

    public Task<bool> HasNonDraftVersionByNumbersAsync(
        Guid farmId, int from, int to, CancellationToken cancellationToken) =>
        dbContext.FarmBaseMapVersions.AsNoTracking()
            .AnyAsync(v => v.FarmId == farmId && v.Status != FarmBaseMapStatus.Draft &&
                           (v.VersionNumber == from || v.VersionNumber == to), cancellationToken);

    public Task<Guid[]> ListIntermediateVersionIdsAsync(
        Guid farmId, int fromVersionNumber, int toVersionNumber, CancellationToken cancellationToken) =>
        dbContext.FarmBaseMapVersions.AsNoTracking()
            .Where(v => v.FarmId == farmId &&
                        v.Status != FarmBaseMapStatus.Draft &&
                        v.VersionNumber > fromVersionNumber &&
                        v.VersionNumber <= toVersionNumber)
            .Select(v => v.Id)
            .ToArrayAsync(cancellationToken);

    public Task<FarmBaseMapVersion?> FindDraftAsync(
        Guid farmId, Guid tenantId, Guid? draftId, Guid? surveyOrderId,
        IReadOnlyCollection<Guid> excludedOrderIds, CancellationToken cancellationToken)
    {
        var versions = dbContext.FarmBaseMapVersions.AsNoTracking()
            .Where(m => m.FarmId == farmId && m.TenantId == tenantId);
        if (draftId is Guid id)
        {
            return versions.SingleOrDefaultAsync(m => m.Id == id, cancellationToken);
        }

        versions = versions.Where(m => m.Status == FarmBaseMapStatus.Draft);
        if (surveyOrderId is Guid orderId)
        {
            versions = versions.Where(m => m.SourceSurveyOrderId == orderId);
        }
        else if (excludedOrderIds.Count > 0)
        {
            versions = versions.Where(m => !excludedOrderIds.Contains(m.SourceSurveyOrderId));
        }

        return versions.OrderByDescending(m => m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
    }

    public Task<MappingCandidateBatch?> FindDraftBatchAsync(
        Guid farmId, Guid draftId, Guid surveyOrderId, CancellationToken cancellationToken) =>
        dbContext.MappingCandidateBatches.AsNoTracking().Include(b => b.Candidates)
            .SingleOrDefaultAsync(
                b => b.FarmBaseMapVersionId == draftId || (b.FarmId == farmId && b.SurveyOrderId == surveyOrderId),
                cancellationToken);

    public Task<MappingCandidateBatch?> FindValidationBatchAsync(
        Guid farmId, Guid draftId, CancellationToken cancellationToken) =>
        dbContext.MappingCandidateBatches.AsNoTracking().Include(b => b.Candidates)
            .SingleOrDefaultAsync(b => b.FarmBaseMapVersionId == draftId && b.FarmId == farmId, cancellationToken);

    public Task<FarmBoundary?> FindBoundaryAsync(Guid boundaryId, CancellationToken cancellationToken) =>
        dbContext.FarmBoundaries.AsNoTracking().SingleOrDefaultAsync(b => b.Id == boundaryId, cancellationToken);

    public Task<List<PoleCountRow>> GetDraftCandidateCountsAsync(Guid farmId, CancellationToken cancellationToken) =>
        CountCandidatesByVersionAsync(
            dbContext.MappingCandidates.AsNoTracking()
                .Where(candidate => candidate.ReviewDecision != MappingCandidateReviewDecision.Reject),
            farmId,
            cancellationToken);

    public Task<List<MissionInfoRow>> GetFarmMissionsAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<MissionInfoRow>(
            @"SELECT id AS ""Id"", mission_code AS ""MissionCode"", started_at AS ""StartedAt"", scheduled_at AS ""ScheduledAt""
              FROM mission.drone_missions
              WHERE farm_id = {0}",
            farmId)
            .ToListAsync(cancellationToken);

    public Task<AreaRow?> GetApprovedBoundaryAreaAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<AreaRow>(
            @"SELECT ST_Area(geometry::geography) / 10000.0 AS ""AreaHa""
              FROM farm.farm_boundaries
              WHERE farm_id = {0} AND status = 'APPROVED'
              ORDER BY reviewed_at DESC NULLS LAST, created_at DESC
              LIMIT 1",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<PoleCountRow>> GetAcceptedCandidateCountsAsync(Guid farmId, CancellationToken cancellationToken) =>
        CountCandidatesByVersionAsync(
            dbContext.MappingCandidates.AsNoTracking().WithAcceptedReviewDecision(),
            farmId,
            cancellationToken);

    public Task<MissionInfoRow?> FindSourceMissionAsync(Guid missionId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<MissionInfoRow>(
            @"SELECT id AS ""Id"", mission_code AS ""MissionCode"", started_at AS ""StartedAt"", scheduled_at AS ""ScheduledAt""
              FROM mission.drone_missions
              WHERE id = {0}",
            missionId)
            .FirstOrDefaultAsync(cancellationToken);

    private static Task<List<PoleCountRow>> CountCandidatesByVersionAsync(
        IQueryable<MappingCandidate> candidates, Guid farmId, CancellationToken cancellationToken) =>
        candidates
            .Where(candidate => candidate.Batch.FarmId == farmId && candidate.Batch.FarmBaseMapVersionId.HasValue)
            .GroupBy(candidate => candidate.Batch.FarmBaseMapVersionId!.Value)
            .Select(group => new PoleCountRow(group.Key, group.Count()))
            .ToListAsync(cancellationToken);

    private IQueryable<FarmBaseMapVersion> VisibleVersions(Guid farmId, IReadOnlyCollection<Guid> excludedOrderIds)
    {
        var versions = dbContext.FarmBaseMapVersions.AsNoTracking().Where(v => v.FarmId == farmId);
        return excludedOrderIds.Count == 0
            ? versions
            : versions.Where(v => v.PublishedAt != null || !excludedOrderIds.Contains(v.SourceSurveyOrderId));
    }
}
