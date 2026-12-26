using AgriDrone.IntegrationContracts.Health;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Application.Features.Processing;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Domain.Processing;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class MissionDiseaseJobDataAccess(
    MissionsDbContext dbContext,
    IMissionImageJobStore jobStore) : IMissionDiseaseJobDataAccess
{
    private sealed record CommercialPolicyRow(Guid PolicyVersionId);

    public Task<ComboCommercialSnapshotRow?> GetCommercialSnapshotAsync(
        Guid orderId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ComboCommercialSnapshotRow>($"""
            SELECT service_code AS "ServiceCode", screens_disease AS "ScreensDisease", business_policy_version_id AS "BusinessPolicyVersionId"
            FROM survey.order_commercial_snapshots
            WHERE survey_order_id = {orderId}
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<CaptureMapRef?> GetV3CaptureMapAsync(
        Guid tenantId,
        Guid farmId,
        Guid? boundaryId,
        Guid mapId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<CaptureMapRef>($"""
            SELECT bm.farm_boundary_version_id AS "BoundaryId", bm.id AS "BaseMapId"
            FROM farm.farm_base_map_versions bm
            WHERE bm.farm_id = {farmId} AND bm.tenant_id = {tenantId}
              AND bm.farm_boundary_version_id = {boundaryId}
              AND bm.status IN ('INTERNAL_APPROVED', 'PUBLISHED')
              AND bm.id = {mapId}
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<CaptureMapRef?> GetPlantHealthCaptureMapAsync(
        Guid tenantId,
        Guid farmId,
        Guid? boundaryId,
        Guid? sourceMapVersionId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<CaptureMapRef>($"""
            SELECT bm.farm_boundary_version_id AS "BoundaryId", bm.id AS "BaseMapId"
            FROM farm.farm_base_map_versions bm
            WHERE bm.farm_id = {farmId} AND bm.tenant_id = {tenantId}
              AND bm.farm_boundary_version_id = {boundaryId}
              AND bm.published_at IS NOT NULL
              AND (bm.id = {sourceMapVersionId} OR EXISTS
                (SELECT 1 FROM farm.zone_map_versions zm WHERE zm.id = {sourceMapVersionId} AND zm.farm_base_map_version_id = bm.id))
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<ComboAttemptRow?> GetProcessingCaptureAttemptAsync(
        Guid tenantId,
        Guid farmId,
        Guid orderId,
        Guid? attemptId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ComboAttemptRow>($"""
            SELECT id AS "Id", input_approval_reference AS "InputApprovalReference",
                   mapping_source_attempt_id AS "MappingSourceAttemptId"
            FROM survey.capture_attempts
            WHERE id = {attemptId} AND order_id = {orderId}
              AND tenant_id = {tenantId} AND farm_id = {farmId} AND status = 'PROCESSING'
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<ComboApprovalRow?> GetCaptureInputApprovalAsync(
        Guid approvalId,
        Guid? attemptId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ComboApprovalRow>($"""
            SELECT id AS "Id", input_manifest_id AS "ManifestId", manifest_fingerprint AS "ManifestHash", processing_job_id AS "ProcessingJobId"
            FROM survey.capture_input_approvals
            WHERE id = {approvalId} AND capture_attempt_id = {attemptId}
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<List<FrozenManifestFileRow>> ListFrozenRawManifestFilesAsync(
        Guid manifestId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<FrozenManifestFileRow>($"""
            SELECT media_asset_id AS "MediaAssetId", sha256 AS "Sha256", size_bytes AS "SizeBytes", media_role AS "MediaRole"
            FROM survey.capture_input_manifest_files
            WHERE manifest_id = {manifestId} AND media_role IN ('RawImage', 'RAW_IMAGE')
            """).ToListAsync(cancellationToken);

    public Task<ComboSnapshotRow?> GetVerifiedMappingSnapshotAsync(
        Guid orderId,
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid attemptId,
        Guid? mappingSourceAttemptId,
        CaptureMapRef map,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ComboSnapshotRow>($"""
            SELECT snapshot.id AS "Id", snapshot.mapping_candidate_batch_id AS "MappingCandidateBatchId"
            FROM survey.survey_orders AS orders
            JOIN survey.survey_order_pole_count_snapshots AS snapshot
                ON snapshot.id = orders.verified_pole_count_snapshot_id AND snapshot.survey_order_id = orders.id
            JOIN survey.capture_attempts AS source
                ON source.id = snapshot.capture_attempt_id AND source.order_id = orders.id
                AND source.tenant_id = snapshot.tenant_id AND source.farm_id = snapshot.farm_id
            JOIN mission.drone_missions AS map_mission
                ON map_mission.id = snapshot.mission_id AND map_mission.capture_attempt_id = source.id
                AND map_mission.survey_order_id = orders.id
                AND map_mission.tenant_id = snapshot.tenant_id AND map_mission.farm_id = snapshot.farm_id
            WHERE orders.id = {orderId}
              AND snapshot.tenant_id = {tenantId} AND snapshot.farm_id = {farmId}
              AND snapshot.capture_attempt_id = {mappingSourceAttemptId ?? attemptId}
              AND snapshot.farm_base_map_version_id = {map.BaseMapId}
              AND snapshot.farm_boundary_version_id = {map.BoundaryId}
              AND (({mappingSourceAttemptId == null} AND snapshot.mission_id = {missionId})
                 OR ({mappingSourceAttemptId != null} AND snapshot.mission_id <> {missionId}
                     AND source.status = 'ACCEPTED' AND source.mapping_source_attempt_id IS NULL
                     AND source.processing_acceptance_receipt = snapshot.id::text))
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<ComboMappingBatchRow?> GetMappingCandidateBatchAsync(
        Guid tenantId,
        Guid farmId,
        Guid batchId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<ComboMappingBatchRow>($"""
            SELECT id AS "Id", mapping_kind AS "MappingKind", status AS "Status"
            FROM farm.mapping_candidate_batches
            WHERE id = {batchId} AND tenant_id = {tenantId} AND farm_id = {farmId}
            """).SingleOrDefaultAsync(cancellationToken);

    public Task<List<AiModelVersion>> ListActiveDiseaseDetectionModelsAsync(CancellationToken cancellationToken) =>
        dbContext.AiModelVersions
            .AsNoTracking()
            .Where(model => model.IsActive && model.ModelType == AiModelType.DiseaseDetection)
            .Take(2)
            .ToListAsync(cancellationToken);

    public Task<List<MissionMedia>> ListActiveMissionMediaAsync(
        Guid missionId,
        IReadOnlyCollection<Guid>? frozenAssetIds,
        CancellationToken cancellationToken)
    {
        var query = dbContext.MissionMedia
            .Include(mm => mm.Media)
            .AsNoTracking()
            .Where(mm =>
                mm.MissionId == missionId &&
                mm.Media.StorageStatus == MediaStorageStatus.Active &&
                mm.Media.DeletedAt == null);

        query = frozenAssetIds is not null
            ? query.Where(mm => frozenAssetIds.Contains(mm.MediaId))
            : query.Where(mm => mm.MediaRole == MissionMediaRole.RawImage);

        return query
            .OrderBy(mm => mm.CapturedAt)
            .ThenBy(mm => mm.Media.StorageKey)
            .ToListAsync(cancellationToken);
    }

    public Task<List<MissionTelemetryPointItem>> ListMissionTelemetryPointsAsync(
        Guid missionId,
        CancellationToken cancellationToken) =>
        dbContext.MissionTelemetryPoints
            .AsNoTracking()
            .Where(point => point.MissionId == missionId)
            .OrderBy(point => point.RecordedAt)
            .Select(point => new MissionTelemetryPointItem(
                point.RecordedAt,
                point.Location.Y,
                point.Location.X,
                (double)(point.AltitudeM ?? 0m)))
            .ToListAsync(cancellationToken);

    public Task<AiModelVersion?> FindDiseaseModelAsync(
        string modelName,
        Guid? modelVersionId,
        CancellationToken cancellationToken)
    {
        var query = dbContext.AiModelVersions
            .AsNoTracking()
            .Where(model => model.ModelType == AiModelType.DiseaseDetection && model.ModelName == modelName);

        query = modelVersionId is null
            ? query.Where(model => model.IsActive)
            : query.Where(model => model.Id == modelVersionId.Value);

        return query.SingleOrDefaultAsync(cancellationToken);
    }

    public async Task ExecuteInSaveTransactionAsync(
        Func<IMissionDiseaseJobSaveSession, CancellationToken, Task> action,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var session = new SaveSession(this, dbContext, jobStore);
        await action(session, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private sealed class SaveSession(
        MissionDiseaseJobDataAccess parent,
        MissionsDbContext dbContext,
        IMissionImageJobStore jobStore) : IMissionDiseaseJobSaveSession
    {
        public Task<ComboOrderLockRow?> LockOrderForUpdateAsync(Guid orderId, CancellationToken cancellationToken) =>
            dbContext.Database.SqlQuery<ComboOrderLockRow>($"""
                SELECT id AS "Id", status::text AS "Status", baseline_map_version_id AS "BaselineMapVersionId"
                FROM survey.survey_orders
                WHERE id = {orderId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);

        public Task<ComboAttemptLockRow?> LockAttemptForUpdateAsync(
            Guid tenantId,
            Guid farmId,
            Guid orderId,
            Guid attemptId,
            CancellationToken cancellationToken) =>
            dbContext.Database.SqlQuery<ComboAttemptLockRow>($"""
                SELECT id AS "Id", status::text AS "Status", input_approval_reference AS "InputApprovalReference",
                       processing_job_reference AS "ProcessingJobReference", mapping_source_attempt_id AS "MappingSourceAttemptId"
                FROM survey.capture_attempts
                WHERE id = {attemptId} AND order_id = {orderId}
                  AND tenant_id = {tenantId} AND farm_id = {farmId}
                FOR UPDATE
                """).SingleOrDefaultAsync(cancellationToken);

        public Task<DroneMission> LockMissionForUpdateAsync(Guid missionId, CancellationToken cancellationToken) =>
            dbContext.DroneMissions
                .FromSqlInterpolated($"SELECT *, xmin FROM mission.drone_missions WHERE id = {missionId} FOR UPDATE")
                .SingleAsync(cancellationToken);

        public async Task<int> GetNextDiseaseJobAttemptNumberAsync(Guid missionId, CancellationToken cancellationToken) =>
            (await dbContext.AiProcessingJobs
                .Where(j => j.MissionId == missionId && j.JobType == AiJobType.DiseaseDetection)
                .Select(j => (int?)j.AttemptNumber)
                .MaxAsync(cancellationToken) ?? 0) + 1;

        public Task<ComboApprovalRow?> GetCaptureInputApprovalAsync(
            Guid approvalId,
            Guid attemptId,
            CancellationToken cancellationToken) =>
            parent.GetCaptureInputApprovalAsync(approvalId, attemptId, cancellationToken);

        public Task<ComboSnapshotRow?> GetVerifiedMappingSnapshotAsync(
            Guid orderId,
            Guid tenantId,
            Guid farmId,
            Guid missionId,
            Guid attemptId,
            Guid? mappingSourceAttemptId,
            CaptureMapRef map,
            CancellationToken cancellationToken) =>
            parent.GetVerifiedMappingSnapshotAsync(
                orderId, tenantId, farmId, missionId, attemptId, mappingSourceAttemptId, map, cancellationToken);

        public async Task<Guid?> GetCommercialPolicyVersionIdAsync(Guid orderId, CancellationToken cancellationToken)
        {
            var row = await dbContext.Database.SqlQuery<CommercialPolicyRow>($"""
                SELECT business_policy_version_id AS "PolicyVersionId"
                FROM survey.order_commercial_snapshots
                WHERE survey_order_id = {orderId}
                """).SingleOrDefaultAsync(cancellationToken);
            return row?.PolicyVersionId;
        }

        public Task<byte[]?> GetFarmBoundaryEwkbAsync(
            Guid tenantId,
            Guid farmId,
            Guid boundaryId,
            CancellationToken cancellationToken) =>
            dbContext.Database.SqlQuery<byte[]?>($"""
                SELECT ST_AsEWKB(geometry) AS "Value"
                FROM farm.farm_boundaries
                WHERE id = {boundaryId}
                  AND farm_id = {farmId}
                  AND tenant_id = {tenantId}
                """).SingleOrDefaultAsync(cancellationToken);

        public Task<List<MissionDiseaseJobProcessor.PlantMatchTarget>> LoadV3MatchTargetsAsync(
            Guid tenantId,
            Guid farmId,
            Guid snapshotId,
            Guid mappingBatchId,
            CancellationToken cancellationToken) =>
            dbContext.Database.SqlQuery<MissionDiseaseJobProcessor.PlantMatchTarget>($"""
                SELECT DISTINCT ON (i.id)
                    COALESCE(i.target_plant_id, p.id) AS "PlantId",
                    COALESCE(p.plant_code, mc.tree_id, 'P-' || COALESCE(i.effective_row_index::text, '0') || '-' || COALESCE(i.effective_column_index::text, '0')) AS "PlantCode",
                    ST_Y(i.effective_position::geometry) AS "Latitude",
                    ST_X(i.effective_position::geometry) AS "Longitude",
                    i.effective_row_index AS "RowIndex",
                    i.effective_column_index AS "ColumnIndex",
                    i.plant_profile_id AS "PlantProfileId",
                    i.mapping_candidate_id AS "MappingCandidateId",
                    i.source_candidate_id AS "SourceCandidateId"
                FROM survey.survey_order_pole_count_snapshot_items i
                JOIN farm.mapping_candidates mc
                  ON mc.id = i.mapping_candidate_id
                 AND mc.batch_id = i.mapping_candidate_batch_id
                LEFT JOIN plant.plants p
                  ON p.farm_id = i.farm_id
                 AND p.lifecycle_status = 'ACTIVE'
                 AND (p.id = i.target_plant_id OR p.plant_profile_id = i.plant_profile_id)
                WHERE i.snapshot_id = {snapshotId}
                  AND i.mapping_candidate_batch_id = {mappingBatchId}
                  AND i.tenant_id = {tenantId}
                  AND i.farm_id = {farmId}
                  AND i.is_accepted = TRUE
                  AND i.plant_profile_id IS NOT NULL
                ORDER BY i.id, (p.id = i.target_plant_id) DESC NULLS LAST, p.created_at DESC NULLS LAST, p.id
                """).ToListAsync(cancellationToken);

        public Task<List<MissionDiseaseJobProcessor.PlantMatchTarget>> LoadFarmPlantMatchTargetsAsync(
            Guid farmId,
            CancellationToken cancellationToken) =>
            dbContext.Database.SqlQueryRaw<MissionDiseaseJobProcessor.PlantMatchTarget>(
                @"SELECT id AS ""PlantId"", plant_code AS ""PlantCode"",
                         ST_Y(location::geometry) AS ""Latitude"",
                         ST_X(location::geometry) AS ""Longitude"",
                         row_index AS ""RowIndex"", column_index AS ""ColumnIndex"",
                         plant_profile_id AS ""PlantProfileId"",
                         NULL::uuid AS ""MappingCandidateId"",
                         NULL::uuid AS ""SourceCandidateId""
                  FROM plant.plants
                  WHERE farm_id = {0} AND lifecycle_status = 'ACTIVE'",
                farmId)
                .ToListAsync(cancellationToken);

        public Task<List<TelemetryHeadingPoint>> ListMissionTelemetryHeadingPointsAsync(
            Guid missionId,
            CancellationToken cancellationToken) =>
            dbContext.MissionTelemetryPoints
                .AsNoTracking()
                .Where(point => point.MissionId == missionId)
                .OrderBy(point => point.RecordedAt)
                .Select(point => new TelemetryHeadingPoint(
                    point.RecordedAt,
                    point.Location.Y,
                    point.Location.X,
                    point.HeadingDeg.HasValue ? (double?)point.HeadingDeg.Value : null,
                    point.SpeedMps.HasValue ? (double?)point.SpeedMps.Value : null))
                .ToListAsync(cancellationToken);

        public Task<List<DiseaseGuideItem>> ListActiveDiseaseGuidesAsync(
            IReadOnlyCollection<string> suspectedClassCodes,
            DateTimeOffset evaluatedAt,
            CancellationToken cancellationToken)
        {
            if (suspectedClassCodes.Count == 0 || !dbContext.Database.IsRelational())
            {
                return Task.FromResult(new List<DiseaseGuideItem>());
            }

            var codes = suspectedClassCodes
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            if (codes.Length == 0)
            {
                return Task.FromResult(new List<DiseaseGuideItem>());
            }

            return dbContext.Database.SqlQuery<DiseaseGuideItem>($"""
                SELECT g.id AS "GuidanceId",
                       g.code AS "Code",
                       g.version_number AS "VersionNumber",
                       g.suspected_class_code AS "SuspectedClassCode",
                       g.source_title AS "SourceTitle",
                       g.source_reference AS "SourceReference",
                       g.guidance_text AS "GuidanceText"
                FROM plant.sourced_guidance g
                JOIN plant.plant_conditions c
                  ON c.id = g.plant_condition_id
                 AND c.revision_number = g.plant_condition_revision_number
                WHERE c.is_active = TRUE
                  AND (c.plant_health_label_kind = 'SuspectedDisease'
                    OR (c.plant_health_label_kind = 'ConfusingNonDisease' AND c.code = {PlantHealthV4Values.SunburnClassCode}))
                  AND g.status = 'Active'
                  AND g.effective_from <= {evaluatedAt}
                  AND (g.effective_to IS NULL OR {evaluatedAt} < g.effective_to)
                  AND UPPER(g.suspected_class_code) = ANY({codes})
                ORDER BY g.suspected_class_code, g.code, g.version_number DESC
                """).ToListAsync(cancellationToken);
        }

        public async Task SaveCompletedRunAsync(
            AiProcessingJob aiJob,
            IReadOnlyCollection<MediaAsset> derivedAssets,
            IReadOnlyCollection<MissionMedia> derivedMissionMedia,
            IReadOnlyCollection<MissionPlantObservation> observations,
            Guid trackingJobId,
            Guid trackingRunId,
            string outputJson,
            DateTimeOffset completedAt,
            CancellationToken cancellationToken)
        {
            dbContext.AiProcessingJobs.Add(aiJob);

            if (derivedAssets.Count > 0)
            {
                dbContext.MediaAssets.AddRange(derivedAssets);
            }

            if (derivedMissionMedia.Count > 0)
            {
                dbContext.MissionMedia.AddRange(derivedMissionMedia);
            }

            if (observations.Count > 0)
            {
                await dbContext.MissionPlantObservations.AddRangeAsync(observations, cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            var updated = await jobStore.FinishAsync(
                trackingJobId, trackingRunId, outputJson, error: null, completedAt, cancellationToken);
            if (updated != 1)
            {
                throw new InvalidOperationException(
                    "Disease detection background job state changed before completion could be committed.");
            }
        }
    }
}
