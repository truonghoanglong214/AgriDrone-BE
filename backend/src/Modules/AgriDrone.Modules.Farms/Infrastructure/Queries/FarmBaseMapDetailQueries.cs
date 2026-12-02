using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Infrastructure.Queries;

internal sealed class FarmBaseMapDetailQueries(FarmsDbContext dbContext) : IFarmBaseMapDetailQueries
{
    public Task<string?> FindBoundaryGeoJsonAsync(Guid boundaryId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<string>(
            @"SELECT ST_AsGeoJSON(geometry, 17) AS ""Value""
              FROM farm.farm_boundaries
              WHERE id = {0}",
            boundaryId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<string?> FindApprovedBoundaryGeoJsonAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<string>(
            @"SELECT ST_AsGeoJSON(geometry, 17) AS ""Value""
              FROM farm.farm_boundaries
              WHERE farm_id = {0} AND status = 'APPROVED'
              ORDER BY reviewed_at DESC NULLS LAST, created_at DESC
              LIMIT 1",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<SnapshotPlantQueryRow>> GetSnapshotPlantsAsync(Guid farmId, Guid versionId, Guid surveyOrderId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<SnapshotPlantQueryRow>(
            @"SELECT COALESCE(p.id, i.target_plant_id, i.plant_profile_id, mc.candidate_id) AS ""Id"",
                     COALESCE(p.plant_code, mc.tree_id, 'P-' || LEFT(i.farm_id::text, 4) || '-' || LPAD(COALESCE(i.effective_row_index, 0)::text, 3, '0') || '-' || LPAD(COALESCE(i.effective_column_index, 0)::text, 3, '0')) AS ""PlantCode"",
                     i.effective_row_index AS ""RowIndex"",
                     i.effective_column_index AS ""ColumnIndex"",
                     ST_Y(i.effective_position::geometry) AS ""Latitude"",
                     ST_X(i.effective_position::geometry) AS ""Longitude"",
                     'ACTIVE' AS ""LifecycleStatus"",
                     i.plant_profile_id AS ""PlantProfileId"",
                     mc.candidate_id AS ""MappingCandidateId""
              FROM survey.survey_order_pole_count_snapshots s
              JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
              LEFT JOIN farm.mapping_candidates mc ON mc.id = i.mapping_candidate_id
              LEFT JOIN plant.plants p ON p.farm_id = i.farm_id AND p.plant_profile_id = i.plant_profile_id
              WHERE s.farm_id = {0}
                AND s.farm_base_map_version_id = {1}
                AND s.survey_order_id = {2}
                AND i.is_accepted
                AND i.is_strictly_in_boundary
              ORDER BY i.effective_row_index, i.effective_column_index, i.id",
            farmId, versionId, surveyOrderId)
            .ToListAsync(cancellationToken);

    public Task<List<PlantQueryRow>> GetVersionPlantsAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantQueryRow>(
            @"SELECT p.id AS ""Id"", p.plant_code AS ""PlantCode"",
                     p.row_index AS ""RowIndex"", p.column_index AS ""ColumnIndex"",
                     ST_Y(p.location::geometry) AS ""Latitude"",
                     ST_X(p.location::geometry) AS ""Longitude"",
                     p.lifecycle_status::text AS ""LifecycleStatus"",
                     p.plant_profile_id AS ""PlantProfileId""
              FROM plant.plants p
              WHERE p.farm_id = {0}
                AND (
                    p.farm_base_map_version_id = {1}
                    OR EXISTS (
                        SELECT 1
                        FROM plant.plant_profile_observations o
                        WHERE o.farm_id = p.farm_id
                          AND o.plant_profile_id = p.plant_profile_id
                          AND o.farm_base_map_version_id = {1}
                    )
                    OR EXISTS (
                        SELECT 1
                        FROM plant.plant_change_events e
                        WHERE e.farm_id = p.farm_id
                          AND e.plant_id = p.id
                          AND e.farm_base_map_version_id = {1}
                          AND e.source::text = 'MISSION_AI'
                    )
                )
              ORDER BY p.row_index, p.column_index",
            farmId, versionId)
            .ToListAsync(cancellationToken);

    public Task<List<VersionCandidateLinkRow>> GetCandidateLinksAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<VersionCandidateLinkRow>(
            @"SELECT mc.candidate_id AS ""SourceCandidateId"",
                     i.plant_profile_id AS ""PlantProfileId"",
                     COALESCE(i.target_plant_id, mc.corrected_matched_plant_id, mc.proposed_matched_plant_id) AS ""TargetPlantId""
              FROM farm.mapping_candidates mc
              JOIN farm.mapping_candidate_batches b ON b.id = mc.batch_id
              LEFT JOIN survey.survey_order_pole_count_snapshot_items i
                ON i.mapping_candidate_id = mc.id
               AND i.mapping_candidate_batch_id = mc.batch_id
              WHERE b.farm_id = {0}
                AND b.farm_base_map_version_id = {1}
                AND mc.review_decision IN ('CreateNew', 'MatchExisting', 'Relocate', 'Replace')",
            farmId, versionId)
            .ToListAsync(cancellationToken);

    public Task<List<CandidateQueryRow>> GetHistoricalCandidatesAsync(Guid versionId, CancellationToken cancellationToken) =>
        ListCandidatesAsync(
            dbContext.MappingCandidates.AsNoTracking().WithAcceptedReviewDecision(),
            versionId,
            cancellationToken);

    public Task<List<CandidateQueryRow>> GetDraftCandidatesAsync(Guid versionId, CancellationToken cancellationToken) =>
        ListCandidatesAsync(
            dbContext.MappingCandidates.AsNoTracking()
                .Where(candidate => candidate.ReviewDecision != MappingCandidateReviewDecision.Reject),
            versionId,
            cancellationToken);

    private static Task<List<CandidateQueryRow>> ListCandidatesAsync(
        IQueryable<MappingCandidate> candidates, Guid versionId, CancellationToken cancellationToken) =>
        candidates
            .Where(candidate => candidate.Batch.FarmBaseMapVersionId == versionId)
            .OrderBy(candidate => candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex)
            .ThenBy(candidate => candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex)
            .Select(candidate => new CandidateQueryRow(
                candidate.CandidateId,
                candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex,
                candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex,
                (candidate.CorrectedPosition ?? candidate.OriginalPosition).Y,
                (candidate.CorrectedPosition ?? candidate.OriginalPosition).X))
            .ToListAsync(cancellationToken);

    public Task<List<ManualChangeEventRow>> GetManualChangesAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<ManualChangeEventRow>(
            @"SELECT id AS ""Id"", plant_id AS ""PlantId"",
                     change_type::text AS ""ChangeType"", source::text AS ""Source"",
                     old_row_index AS ""OldRow"", new_row_index AS ""NewRow"",
                     old_column_index AS ""OldCol"", new_column_index AS ""NewCol"",
                     ST_Y(old_location::geometry) AS ""OldLat"", ST_X(old_location::geometry) AS ""OldLon"",
                     ST_Y(new_location::geometry) AS ""NewLat"", ST_X(new_location::geometry) AS ""NewLon"",
                     old_lifecycle_status::text AS ""OldLifecycleStatus"",
                     new_lifecycle_status::text AS ""NewLifecycleStatus"",
                     notes AS ""Notes"", created_at AS ""CreatedAt""
              FROM plant.plant_change_events
              WHERE farm_id = {0} AND farm_base_map_version_id = {1}
                AND source::text = 'MANUAL'
              ORDER BY created_at DESC",
            farmId, versionId)
            .ToListAsync(cancellationToken);
}
