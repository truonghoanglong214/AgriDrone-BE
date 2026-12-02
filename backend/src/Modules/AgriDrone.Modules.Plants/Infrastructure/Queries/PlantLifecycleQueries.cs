using System.Data;
using AgriDrone.Modules.Plants.Application.Abstractions.Queries;
using AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;
using AgriDrone.Modules.Plants.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.EntityFrameworkCore;
using static AgriDrone.Modules.Plants.Infrastructure.Queries.PlantLifecycleLineage;

namespace AgriDrone.Modules.Plants.Infrastructure.Queries;

internal sealed class PlantLifecycleQueries(
    PlantsDbContext dbContext,
    IExecutionContext executionContext,
    IEffectiveAccessService effectiveAccess,
    ISystemManagerAccessService managerAccess) : IPlantLifecycleQueries
{
    public async Task<Result<PlantLifecycleHistoryResponse>> GetHistoryAsync(
        Guid farmId,
        Guid plantId,
        CancellationToken cancellationToken = default)
    {
        if (executionContext.ActorId is not Guid actorId)
            return PlantNotFound();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        var farmTenant = await dbContext.Database.SqlQuery<Guid?>($"""
            SELECT tenant_id AS "Value"
            FROM farm.farms
            WHERE id = {farmId} AND status = 'ACTIVE' AND deleted_at IS NULL
            """).SingleOrDefaultAsync(cancellationToken);
        if (farmTenant is not Guid tenantId)
            return PlantNotFound();

        var manager = await managerAccess.ResolveFarmAccessAsync(farmId, cancellationToken);
        var canReadInternal = manager.IsAllowed && manager.TenantId == tenantId && manager.FarmId == farmId;
        if (!canReadInternal &&
            (executionContext.TenantId != tenantId ||
             !(await effectiveAccess.CheckFarmAsync(
                 actorId, tenantId, farmId, FarmAccessLevel.Member, cancellationToken)).IsAllowed))
        {
            return PlantNotFound();
        }

        var farmPlants = await LoadFarmPlantsAsync(farmId, cancellationToken);
        var plantById = farmPlants.ToDictionary(p => p.Id);
        if (!plantById.TryGetValue(plantId, out var requestedPlant))
            return PlantNotFound();

        var farmProfiles = await LoadFarmProfilesAsync(tenantId, farmId, cancellationToken);
        var profileById = farmProfiles.ToDictionary(p => p.Id);

        var mapVersions = await LoadMapVersionsAsync(tenantId, farmId, cancellationToken);
        var mapById = mapVersions.ToDictionary(m => m.Id);

        var releasedV3Maps = await LoadReleasedV3MapsAsync(tenantId, farmId, cancellationToken);
        var releasedByMapId = releasedV3Maps.ToDictionary(r => r.MapId);

        if (!canReadInternal && !await IsPlantVisibleToOwnerAsync(
                requestedPlant, mapById, releasedByMapId, cancellationToken))
        {
            return PlantNotFound();
        }

        var (lineagePlants, lineageProfileIds) = BuildChain(
            requestedPlant, farmPlants, plantById, farmProfiles, profileById,
            canReadInternal, mapById, releasedByMapId);

        var lineagePlantIds = lineagePlants.Select(p => p.Id).ToArray();
        var lineageProfileArray = lineageProfileIds.ToArray();
        var lineagePlantById = lineagePlants.ToDictionary(p => p.Id);

        var events = await LoadVisibleChangeEventsAsync(
            farmId, lineagePlantIds, canReadInternal, releasedByMapId, cancellationToken);

        var observations = lineageProfileArray.Length == 0
            ? []
            : await LoadVisibleProfileObservationsAsync(
                farmId, lineageProfileArray, canReadInternal, releasedByMapId, cancellationToken);

        var diseaseHistory = await PlantLifecycleDiseaseQueries.LoadAsync(
            dbContext, tenantId, farmId, lineagePlantIds, lineageProfileArray,
            canReadInternal, releasedByMapId, cancellationToken);

        var effectiveCurrent = await ResolveEffectiveCurrentStateAsync(
            requestedPlant, canReadInternal, mapById, releasedByMapId, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        var timeline = BuildTimeline(
            requestedPlant, effectiveCurrent, lineagePlantById, lineagePlants,
            events, observations, mapById);

        return Result.Success(new PlantLifecycleHistoryResponse(
            PlantId: requestedPlant.Id,
            FarmId: requestedPlant.FarmId,
            PlantCode: requestedPlant.PlantCode,
            CurrentLocation: effectiveCurrent.Location,
            CurrentRow: effectiveCurrent.RowIndex,
            CurrentCol: effectiveCurrent.ColumnIndex,
            LifecycleStatus: effectiveCurrent.LifecycleStatus,
            CurrentMapVersionId: effectiveCurrent.MapVersionId,
            MappedAt: effectiveCurrent.MappedAt,
            CreatedAt: requestedPlant.CreatedAt,
            Timeline: timeline,
            DiseaseHistory: diseaseHistory));
    }

    private Task<List<PlantNodeRow>> LoadFarmPlantsAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<PlantNodeRow>($"""
            SELECT p.id AS "Id", p.farm_id AS "FarmId", p.plant_code AS "PlantCode",
                   p.row_index AS "RowIndex", p.column_index AS "ColumnIndex",
                   ST_Y(p.location::geometry) AS "Lat", ST_X(p.location::geometry) AS "Lon",
                   p.lifecycle_status::text AS "LifecycleStatus",
                   p.farm_base_map_version_id AS "CurrentMapVersionId",
                   p.plant_profile_id AS "PlantProfileId",
                   p.replaced_plant_id AS "ReplacedPlantId",
                   p.created_from_mission_id AS "CreatedFromMissionId",
                   p.mapped_at AS "MappedAt", p.created_at AS "CreatedAt"
            FROM plant.plants p
            WHERE p.farm_id = {farmId}
            """).ToListAsync(cancellationToken);

    private Task<List<ProfileNodeRow>> LoadFarmProfilesAsync(
        Guid tenantId, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ProfileNodeRow>($"""
            SELECT pp.id AS "Id",
                   pp.predecessor_profile_id AS "PredecessorProfileId",
                   pp.baseline_map_version_id AS "BaselineMapVersionId",
                   pp.current_map_version_id AS "CurrentMapVersionId"
            FROM plant.plant_profiles pp
            WHERE pp.tenant_id = {tenantId} AND pp.farm_id = {farmId}
            """).ToListAsync(cancellationToken);

    private Task<List<MapVersionRow>> LoadMapVersionsAsync(
        Guid tenantId, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<MapVersionRow>($"""
            SELECT m.id AS "Id", m.version_number AS "VersionNumber", m.status::text AS "Status",
                   m.source_survey_order_id AS "SourceSurveyOrderId", m.source_mission_id AS "SourceMissionId",
                   o.scope::text AS "Scope", o.status::text AS "OrderStatus",
                   m.published_at AS "PublishedAt", m.created_at AS "CreatedAt"
            FROM farm.farm_base_map_versions m
            LEFT JOIN survey.survey_orders o ON o.id = m.source_survey_order_id
                AND o.tenant_id = m.tenant_id AND o.farm_id = m.farm_id
            WHERE m.tenant_id = {tenantId} AND m.farm_id = {farmId}
            """).ToListAsync(cancellationToken);

    private Task<List<ReleasedV3MapRow>> LoadReleasedV3MapsAsync(
        Guid tenantId, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ReleasedV3MapRow>($"""
            SELECT m.id AS "MapId", o.id AS "OrderId", m.source_mission_id AS "SourceMissionId",
                   r.approval_id AS "ApprovalId", r.published_at AS "PublishedAt",
                   r.media_ids AS "MediaIds"
            FROM survey.v3_survey_releases r
            JOIN farm.farm_base_map_versions m ON m.id = r.map_id
                AND m.source_survey_order_id = r.survey_order_id
                AND m.tenant_id = r.tenant_id AND m.farm_id = r.farm_id
            JOIN survey.survey_orders o ON o.id = r.survey_order_id
                AND o.tenant_id = r.tenant_id AND o.farm_id = r.farm_id
            WHERE r.tenant_id = {tenantId} AND r.farm_id = {farmId}
              AND o.scope = 'V3'::system.contract_scope AND o.status <> 'CANCELLED'
              AND m.status IN ('PUBLISHED', 'SUPERSEDED')
              AND NOT EXISTS (
                  SELECT 1
                  FROM survey.quality_refund_cases c
                  WHERE c.v3_publication_id = r.id AND c.status = 'Refunded'
              )
            """).ToListAsync(cancellationToken);

    private async Task<bool> IsPlantVisibleToOwnerAsync(
        PlantNodeRow plant,
        IReadOnlyDictionary<Guid, MapVersionRow> mapById,
        IReadOnlyDictionary<Guid, ReleasedV3MapRow> releasedByMapId,
        CancellationToken cancellationToken)
    {
        if (plant.CreatedFromMissionId is Guid createdMissionId)
        {
            var missionIsUnreleasedV3 = await dbContext.Database.SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1
                    FROM mission.drone_missions dm
                    LEFT JOIN survey.survey_orders o ON o.id = dm.survey_order_id
                    WHERE dm.id = {createdMissionId}
                      AND (dm.capture_attempt_id IS NOT NULL OR o.scope = 'V3'::system.contract_scope)
                      AND NOT EXISTS (
                          SELECT 1
                          FROM survey.v3_survey_releases r
                          JOIN farm.farm_base_map_versions m ON m.id = r.map_id
                              AND m.source_survey_order_id = r.survey_order_id
                          WHERE r.survey_order_id = dm.survey_order_id
                            AND m.source_mission_id = dm.id
                            AND m.status IN ('PUBLISHED', 'SUPERSEDED')
                            AND NOT EXISTS (
                                SELECT 1 FROM survey.quality_refund_cases c
                                WHERE c.v3_publication_id = r.id AND c.status = 'Refunded'
                            )
                      )
                ) AS "Value"
                """).SingleAsync(cancellationToken);

            if (missionIsUnreleasedV3)
                return false;
        }

        if (plant.CurrentMapVersionId is null ||
            IsMapVisibleToOwner(plant.CurrentMapVersionId.Value, mapById, releasedByMapId))
        {
            return true;
        }

        if (plant.PlantProfileId is Guid profileId && releasedByMapId.Count > 0)
        {
            var releasedMapIds = releasedByMapId.Keys.ToArray();
            var hasReleasedSnapshot = await dbContext.Database.SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1
                    FROM survey.survey_order_pole_count_snapshots s
                    JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
                    WHERE s.farm_id = {plant.FarmId}
                      AND s.farm_base_map_version_id = ANY({releasedMapIds})
                      AND i.is_accepted AND i.is_strictly_in_boundary
                      AND (i.plant_profile_id = {profileId} OR i.target_plant_id = {plant.Id})
                ) AS "Value"
                """).SingleAsync(cancellationToken);
            if (hasReleasedSnapshot)
                return true;
        }

        return await dbContext.Database.SqlQuery<bool>($"""
            SELECT EXISTS (
                SELECT 1
                FROM plant.plant_change_events e
                LEFT JOIN farm.farm_base_map_versions fm ON fm.id = e.farm_base_map_version_id
                LEFT JOIN mission.drone_missions dm ON dm.id = e.mission_id
                LEFT JOIN survey.survey_orders o ON o.id = COALESCE(e.source_survey_order_id, fm.source_survey_order_id, dm.survey_order_id)
                WHERE e.farm_id = {plant.FarmId}
                  AND e.plant_id = {plant.Id}
                  AND dm.capture_attempt_id IS NULL
                  AND (o.id IS NULL OR (o.scope = 'LEGACY'::system.contract_scope AND o.status <> 'CANCELLED'))
                  AND (fm.id IS NULL OR fm.status IN ('PUBLISHED', 'SUPERSEDED'))
            ) AS "Value"
            """).SingleAsync(cancellationToken);
    }

    private async Task<List<ChangeEventRow>> LoadVisibleChangeEventsAsync(
        Guid farmId,
        Guid[] lineagePlantIds,
        bool canReadInternal,
        Dictionary<Guid, ReleasedV3MapRow> releasedByMapId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<ChangeEventRow>($"""
            SELECT e.id AS "Id",
                   e.plant_id AS "PlantId",
                   e.change_type::text AS "ChangeType",
                   e.source::text AS "Source",
                   ST_Y(e.old_location::geometry) AS "OldLat",
                   ST_X(e.old_location::geometry) AS "OldLon",
                   ST_Y(e.new_location::geometry) AS "NewLat",
                   ST_X(e.new_location::geometry) AS "NewLon",
                   e.old_row_index AS "OldRow",
                   e.new_row_index AS "NewRow",
                   e.old_column_index AS "OldCol",
                   e.new_column_index AS "NewCol",
                   e.notes AS "Notes",
                   e.mission_id AS "MissionId",
                   m.mission_code AS "MissionCode",
                   e.created_by AS "CreatedBy",
                   e.created_at AS "CreatedAt",
                   e.farm_base_map_version_id AS "FarmBaseMapVersionId",
                   fm.version_number AS "VersionNumber",
                   COALESCE(e.source_survey_order_id, fm.source_survey_order_id, m.survey_order_id) AS "SourceSurveyOrderId",
                   o.scope::text AS "OrderScope",
                   m.capture_attempt_id AS "MissionCaptureAttemptId",
                   m.survey_order_id AS "MissionOrderId"
            FROM plant.plant_change_events e
            LEFT JOIN mission.drone_missions m ON m.id = e.mission_id
            LEFT JOIN farm.farm_base_map_versions fm ON fm.id = e.farm_base_map_version_id
            LEFT JOIN survey.survey_orders o ON o.id = COALESCE(e.source_survey_order_id, fm.source_survey_order_id, m.survey_order_id)
            WHERE e.farm_id = {farmId}
              AND e.plant_id = ANY({lineagePlantIds})
            ORDER BY e.created_at ASC, e.id ASC
            """).ToListAsync(cancellationToken);

        if (canReadInternal)
            return rows;

        return rows.Where(e =>
        {
            var isV3 = e.MissionCaptureAttemptId.HasValue ||
                       string.Equals(e.OrderScope, "V3", StringComparison.OrdinalIgnoreCase);
            if (!isV3)
                return true;

            return e.FarmBaseMapVersionId is Guid mapId &&
                   releasedByMapId.TryGetValue(mapId, out var release) &&
                   (!e.SourceSurveyOrderId.HasValue || e.SourceSurveyOrderId.Value == release.OrderId) &&
                   (!e.MissionOrderId.HasValue || e.MissionOrderId.Value == release.OrderId) &&
                   (!e.MissionId.HasValue || !release.SourceMissionId.HasValue || e.MissionId.Value == release.SourceMissionId.Value) &&
                   e.CreatedAt <= release.PublishedAt;
        }).ToList();
    }

    private async Task<List<ProfileObservationRow>> LoadVisibleProfileObservationsAsync(
        Guid farmId,
        Guid[] lineageProfileIds,
        bool canReadInternal,
        Dictionary<Guid, ReleasedV3MapRow> releasedByMapId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<ProfileObservationRow>($"""
            SELECT obs.id AS "Id",
                   obs.plant_profile_id AS "PlantProfileId",
                   obs.survey_order_id AS "SurveyOrderId",
                   obs.farm_base_map_version_id AS "FarmBaseMapVersionId",
                   fm.version_number AS "VersionNumber",
                   o.scope::text AS "OrderScope",
                   fm.source_mission_id AS "MissionId",
                   dm.mission_code AS "MissionCode",
                   ST_Y(obs.observed_location::geometry) AS "Lat",
                   ST_X(obs.observed_location::geometry) AS "Lon",
                   obs.observed_distance_m AS "ObservedDistanceM",
                   obs.observed_by AS "ObservedBy",
                   obs.observed_at AS "ObservedAt"
            FROM plant.plant_profile_observations obs
            JOIN farm.farm_base_map_versions fm ON fm.id = obs.farm_base_map_version_id
            LEFT JOIN survey.survey_orders o ON o.id = obs.survey_order_id
            LEFT JOIN mission.drone_missions dm ON dm.id = fm.source_mission_id
            WHERE obs.farm_id = {farmId}
              AND obs.plant_profile_id = ANY({lineageProfileIds})
              AND fm.status::text <> 'DRAFT'
            ORDER BY fm.version_number ASC, obs.observed_at ASC, obs.id ASC
            """).ToListAsync(cancellationToken);

        if (canReadInternal)
            return rows;

        return rows.Where(obs =>
            !string.Equals(obs.OrderScope, "V3", StringComparison.OrdinalIgnoreCase) ||
            (releasedByMapId.TryGetValue(obs.FarmBaseMapVersionId, out var rel) && obs.SurveyOrderId == rel.OrderId))
            .ToList();
    }

    private async Task<EffectiveCurrentState> ResolveEffectiveCurrentStateAsync(
        PlantNodeRow plant,
        bool canReadInternal,
        IReadOnlyDictionary<Guid, MapVersionRow> mapById,
        IReadOnlyDictionary<Guid, ReleasedV3MapRow> releasedByMapId,
        CancellationToken cancellationToken)
    {
        var liveLoc = (plant.Lat.HasValue && plant.Lon.HasValue)
            ? new GeoPointDto(plant.Lat.Value, plant.Lon.Value)
            : null;

        if (canReadInternal ||
            !plant.CurrentMapVersionId.HasValue ||
            IsMapVisibleToOwner(plant.CurrentMapVersionId.Value, mapById, releasedByMapId))
        {
            return new EffectiveCurrentState(
                liveLoc, plant.RowIndex, plant.ColumnIndex,
                plant.LifecycleStatus, plant.CurrentMapVersionId, plant.MappedAt);
        }

        // The live Plant row was updated by an unreleased V3 approval; resolve Owner's latest released state.
        if (plant.PlantProfileId is Guid profileId && releasedByMapId.Count > 0)
        {
            var releasedMapIds = releasedByMapId.Keys.ToArray();
            var latestReleased = await dbContext.Database.SqlQuery<ReleasedSnapshotStateRow>($"""
                SELECT s.farm_base_map_version_id AS "MapVersionId",
                       i.effective_row_index AS "RowIndex",
                       i.effective_column_index AS "ColumnIndex",
                       ST_Y(i.effective_position::geometry) AS "Lat",
                       ST_X(i.effective_position::geometry) AS "Lon",
                       r.published_at AS "PublishedAt"
                FROM survey.v3_survey_releases r
                JOIN survey.survey_internal_approved_result_revisions a ON a.id = r.approval_id
                    AND a.survey_order_id = r.survey_order_id
                    AND a.tenant_id = r.tenant_id AND a.farm_id = r.farm_id
                JOIN survey.survey_order_pole_count_snapshots s ON s.id = a.pole_count_snapshot_id
                    AND s.survey_order_id = r.survey_order_id
                JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
                WHERE r.farm_id = {plant.FarmId}
                  AND r.map_id = ANY({releasedMapIds})
                  AND i.is_accepted AND i.is_strictly_in_boundary
                  AND (i.plant_profile_id = {profileId} OR i.target_plant_id = {plant.Id})
                  AND NOT EXISTS (
                      SELECT 1 FROM survey.quality_refund_cases c
                      WHERE c.v3_publication_id = r.id AND c.status = 'Refunded'
                  )
                ORDER BY r.published_at DESC
                LIMIT 1
                """).FirstOrDefaultAsync(cancellationToken);

            if (latestReleased is not null)
            {
                return new EffectiveCurrentState(
                    new GeoPointDto(latestReleased.Lat, latestReleased.Lon),
                    latestReleased.RowIndex,
                    latestReleased.ColumnIndex,
                    "ACTIVE",
                    latestReleased.MapVersionId,
                    latestReleased.PublishedAt);
            }
        }

        return new EffectiveCurrentState(
            liveLoc, plant.RowIndex, plant.ColumnIndex,
            plant.LifecycleStatus, plant.CurrentMapVersionId, plant.MappedAt);
    }

    private static List<PlantLifecycleEventItemDto> BuildTimeline(
        PlantNodeRow requestedPlant,
        EffectiveCurrentState effectiveCurrent,
        Dictionary<Guid, PlantNodeRow> lineagePlantById,
        List<PlantNodeRow> lineagePlants,
        List<ChangeEventRow> events,
        List<ProfileObservationRow> observations,
        Dictionary<Guid, MapVersionRow> mapById)
    {
        var timeline = new List<PlantLifecycleEventItemDto>();
        var coveredVersions = new HashSet<Guid>();

        foreach (var e in events)
        {
            if (e.FarmBaseMapVersionId is Guid verId)
                coveredVersions.Add(verId);

            GeoPointDto? oldPos = (e.OldLat.HasValue && e.OldLon.HasValue) ? new GeoPointDto(e.OldLat.Value, e.OldLon.Value) : null;
            GeoPointDto? newPos = (e.NewLat.HasValue && e.NewLon.HasValue) ? new GeoPointDto(e.NewLat.Value, e.NewLon.Value) : null;

            lineagePlantById.TryGetValue(e.PlantId ?? Guid.Empty, out var eventPlant);
            var isReplacement = eventPlant is not null &&
                                eventPlant.ReplacedPlantId.HasValue &&
                                e.CreatedAt == eventPlant.CreatedAt;

            var versionNumber = e.VersionNumber ?? (e.FarmBaseMapVersionId.HasValue && mapById.TryGetValue(e.FarmBaseMapVersionId.Value, out var mv) ? mv.VersionNumber : null);

            timeline.Add(new PlantLifecycleEventItemDto(
                EventId: e.Id,
                ChangeType: e.ChangeType,
                Source: e.Source,
                Summary: GenerateHumanReadableSummary(e, eventPlant, isReplacement),
                OldPosition: oldPos,
                NewPosition: newPos,
                OldRow: e.OldRow,
                NewRow: e.NewRow,
                OldCol: e.OldCol,
                NewCol: e.NewCol,
                Notes: e.Notes,
                MissionId: e.MissionId,
                MissionCode: e.MissionCode,
                CreatedBy: e.CreatedBy,
                CreatedAt: e.CreatedAt,
                FarmBaseMapVersionId: e.FarmBaseMapVersionId,
                VersionNumber: versionNumber,
                PlantId: e.PlantId,
                PlantCode: eventPlant?.PlantCode));
        }

        // Synthesize MatchExisting version milestones from plant_profile_observations when no change event exists for that map version.
        var plantByProfileId = lineagePlants
            .Where(p => p.PlantProfileId.HasValue)
            .GroupBy(p => p.PlantProfileId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var obs in observations)
        {
            if (!coveredVersions.Add(obs.FarmBaseMapVersionId))
                continue;

            plantByProfileId.TryGetValue(obs.PlantProfileId, out var obsPlant);
            var pos = new GeoPointDto(obs.Lat, obs.Lon);
            var verLabel = obs.VersionNumber.HasValue ? $"v{obs.VersionNumber.Value}" : "mới";
            var summary = obs.ObservedDistanceM > 0
                ? $"Xác nhận trụ khớp giữ nguyên vị trí tại bản đồ {verLabel} (sai lệch GPS {obs.ObservedDistanceM:F2}m)"
                : $"Xác nhận trụ khớp giữ nguyên vị trí tại bản đồ {verLabel}";

            timeline.Add(new PlantLifecycleEventItemDto(
                EventId: obs.Id,
                ChangeType: "MATCH_EXISTING",
                Source: "MISSION_AI",
                Summary: summary,
                OldPosition: pos,
                NewPosition: pos,
                OldRow: obsPlant?.RowIndex,
                NewRow: obsPlant?.RowIndex,
                OldCol: obsPlant?.ColumnIndex,
                NewCol: obsPlant?.ColumnIndex,
                Notes: null,
                MissionId: obs.MissionId,
                MissionCode: obs.MissionCode,
                CreatedBy: obs.ObservedBy,
                CreatedAt: obs.ObservedAt,
                FarmBaseMapVersionId: obs.FarmBaseMapVersionId,
                VersionNumber: obs.VersionNumber,
                PlantId: obsPlant?.Id ?? requestedPlant.Id,
                PlantCode: obsPlant?.PlantCode ?? requestedPlant.PlantCode));
        }

        timeline.Sort((a, b) =>
        {
            var cmp = a.CreatedAt.CompareTo(b.CreatedAt);
            return cmp != 0 ? cmp : (a.VersionNumber ?? int.MaxValue).CompareTo(b.VersionNumber ?? int.MaxValue);
        });

        if (timeline.Count == 0)
        {
            var fallbackVersion = effectiveCurrent.MapVersionId.HasValue &&
                                  mapById.TryGetValue(effectiveCurrent.MapVersionId.Value, out var mv)
                ? mv.VersionNumber
                : (int?)null;

            timeline.Add(new PlantLifecycleEventItemDto(
                EventId: Guid.NewGuid(),
                ChangeType: "INITIAL_REGISTRATION",
                Source: "SYSTEM",
                Summary: $"Trụ cây được định danh lần đầu tại Hàng {effectiveCurrent.RowIndex ?? 0}, Cột {effectiveCurrent.ColumnIndex ?? 0}",
                OldPosition: null,
                NewPosition: effectiveCurrent.Location,
                OldRow: null,
                NewRow: effectiveCurrent.RowIndex,
                OldCol: null,
                NewCol: effectiveCurrent.ColumnIndex,
                Notes: "Khởi tạo từ bản đồ cơ sở",
                MissionId: null,
                MissionCode: null,
                CreatedBy: null,
                CreatedAt: effectiveCurrent.MappedAt ?? requestedPlant.CreatedAt,
                FarmBaseMapVersionId: effectiveCurrent.MapVersionId,
                VersionNumber: fallbackVersion,
                PlantId: requestedPlant.Id,
                PlantCode: requestedPlant.PlantCode));
        }

        return timeline;
    }

    private static Result<PlantLifecycleHistoryResponse> PlantNotFound() =>
        Result.Failure<PlantLifecycleHistoryResponse>(
            AppError.NotFound("Plant.NotFound", "Plant was not found."));

    private static string GenerateHumanReadableSummary(
        ChangeEventRow e,
        PlantNodeRow? eventPlant,
        bool isReplacement)
    {
        var type = e.ChangeType?.ToUpperInvariant() ?? string.Empty;
        if (isReplacement)
        {
            var codeLabel = eventPlant is not null ? $" ({eventPlant.PlantCode})" : string.Empty;
            return $"Thay thế trụ cũ bằng trụ mới{codeLabel} tại Hàng {e.NewRow ?? 0}, Cột {e.NewCol ?? 0}";
        }

        return type switch
        {
            "NEW_PLANT" or "NEWPLANT" => $"Trụ cây mới được thêm vào bản đồ tại Hàng {e.NewRow ?? 0}, Cột {e.NewCol ?? 0}",
            "MAPPING_DIFFERENCE" or "MAPPINGDIFFERENCE" when e.OldLat.HasValue && e.NewLat.HasValue =>
                $"Nắn chỉnh tọa độ trụ từ (Lat: {e.OldLat:F6}, Lon: {e.OldLon:F6}) sang (Lat: {e.NewLat:F6}, Lon: {e.NewLon:F6})",
            "REMOVED_PLANT" or "REMOVEDPLANT" => "Trụ cây đã bị nhổ bỏ hoặc phá hủy khỏi quy hoạch vườn",
            "DEAD_PLANT" or "DEADPLANT" => "Trụ cây được ghi nhận đã chết",
            "MISSING_PLANT" or "MISSINGPLANT" => "Trụ cây không còn xuất hiện trong đợt quét khảo sát mới",
            _ => !string.IsNullOrWhiteSpace(e.Notes) ? e.Notes : $"Cập nhật trạng thái cây: {e.ChangeType}"
        };
    }
}
