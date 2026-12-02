using AgriDrone.Modules.Farms.Domain.Maps;

using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Infrastructure.Queries;

internal sealed class FarmBaseMapComparisonQueries(FarmsDbContext dbContext) : IFarmBaseMapComparisonQueries
{
    public Task<List<ChangeEventRow>> GetChangeEventsAsync(Guid farmId, Guid[] versionIds, DateTimeOffset fromDate, DateTimeOffset toDate, bool manualOnly, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<ChangeEventRow>(
            @"SELECT id AS ""Id"", plant_id AS ""PlantId"", change_type::text AS ""ChangeType"",
                     ST_Y(old_location::geometry) AS ""OldLat"", ST_X(old_location::geometry) AS ""OldLon"",
                     ST_Y(new_location::geometry) AS ""NewLat"", ST_X(new_location::geometry) AS ""NewLon"",
                     old_row_index AS ""OldRow"", new_row_index AS ""NewRow"",
                     old_column_index AS ""OldCol"", new_column_index AS ""NewCol"",
                     notes AS ""Notes"", created_at AS ""CreatedAt""
              FROM plant.plant_change_events
              WHERE farm_id = {0}
                AND ((farm_base_map_version_id IS NOT NULL AND farm_base_map_version_id = ANY({1}))
                     OR (farm_base_map_version_id IS NULL AND created_at > {2} AND created_at <= {3}))
                AND ({4} = false OR source::text = 'MANUAL')
              ORDER BY created_at ASC",
            farmId, versionIds, fromDate, toDate, manualOnly)
            .ToListAsync(cancellationToken);

    public Task<List<ReplaceLinkRow>> GetReplaceLinksAsync(Guid farmId, int fromVersionNumber, int toVersionNumber, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<ReplaceLinkRow>(
            @"SELECT i.target_plant_profile_id AS ""OldProfileId"",
                     i.plant_profile_id AS ""NewProfileId""
              FROM survey.survey_order_pole_count_snapshots s
              JOIN farm.farm_base_map_versions m
                ON m.id = s.farm_base_map_version_id
               AND m.source_survey_order_id = s.survey_order_id
              JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
              WHERE s.farm_id = {0}
                AND m.version_number > {1}
                AND m.version_number <= {2}
                AND i.is_accepted
                AND i.is_strictly_in_boundary
                AND i.review_decision = 'Replace'
                AND i.target_plant_profile_id IS NOT NULL
                AND i.plant_profile_id IS NOT NULL
              ORDER BY m.version_number ASC, i.id ASC",
            farmId, fromVersionNumber, toVersionNumber)
            .ToListAsync(cancellationToken);

    public async Task<(bool IsV3Snapshot, List<PoleRow> Poles)> LoadVersionPolesAsync(
        Guid farmId,
        FarmBaseMapVersion version,
        CancellationToken cancellationToken)
    {
        var snapshotRows = await dbContext.Database.SqlQueryRaw<PoleRow>(
            @"SELECT mc.candidate_id AS ""CandidateId"",
                     COALESCE(p.id, i.target_plant_id) AS ""TargetPlantId"",
                     i.plant_profile_id AS ""PlantProfileId"",
                     i.target_plant_profile_id AS ""TargetPlantProfileId"",
                     COALESCE(p.plant_code, mc.tree_id) AS ""PlantCode"",
                     i.effective_row_index AS ""RowIndex"",
                     i.effective_column_index AS ""ColumnIndex"",
                     ST_Y(i.effective_position::geometry) AS ""Lat"",
                     ST_X(i.effective_position::geometry) AS ""Lon"",
                     ST_Y(i.previous_position::geometry) AS ""PrevLat"",
                     ST_X(i.previous_position::geometry) AS ""PrevLon"",
                     i.review_decision AS ""ReviewDecision""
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
            farmId, version.Id, version.SourceSurveyOrderId)
            .ToListAsync(cancellationToken);

        if (snapshotRows.Count > 0)
        {
            return (true, snapshotRows);
        }

        var hasV3Snapshot = await dbContext.Database.SqlQueryRaw<bool>(
            @"SELECT EXISTS (
                  SELECT 1
                  FROM survey.survey_order_pole_count_snapshots s
                  WHERE s.farm_id = {0}
                    AND s.farm_base_map_version_id = {1}
                    AND s.survey_order_id = {2}
              ) AS ""Value""",
            farmId, version.Id, version.SourceSurveyOrderId)
            .FirstOrDefaultAsync(cancellationToken);

        if (hasV3Snapshot)
        {
            return (true, snapshotRows);
        }

        var candidateRows = await dbContext.MappingCandidates.AsNoTracking()
            .WithAcceptedReviewDecision()
            .Where(candidate => candidate.Batch.FarmBaseMapVersionId == version.Id)
            .Select(candidate => new PoleRow(
                candidate.CandidateId,
                candidate.CorrectedMatchedPlantId ?? candidate.ProposedMatchedPlantId,
                null,
                null,
                candidate.TreeId,
                candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex,
                candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex,
                (candidate.CorrectedPosition ?? candidate.OriginalPosition).Y,
                (candidate.CorrectedPosition ?? candidate.OriginalPosition).X,
                null,
                null,
                candidate.ReviewDecision.ToString()))
            .ToListAsync(cancellationToken);

        return (false, candidateRows);
    }
}
