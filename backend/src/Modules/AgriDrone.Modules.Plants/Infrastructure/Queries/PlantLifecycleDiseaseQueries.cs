using System.Text.Json;
using AgriDrone.IntegrationContracts.Health;
using AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;
using AgriDrone.Modules.Plants.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Plants.Infrastructure.Queries;

internal static class PlantLifecycleDiseaseQueries
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record V3ApprovedVersionRow(
        Guid ApprovalId,
        Guid SurveyOrderId,
        Guid FarmBaseMapVersionId,
        int VersionNumber,
        Guid MappingMissionId,
        string? MappingMissionCode,
        Guid PoleCountSnapshotId,
        string ServiceCode,
        bool ScreensDisease,
        Guid? ComboBatchId,
        Guid? ComboReviewRevisionId,
        string? ComboReviewFingerprint,
        DateTimeOffset ReviewedAt,
        Guid? ReleaseId,
        DateTimeOffset? PublishedAt,
        Guid[]? ReleasedMediaIds,
        bool IsRefunded);

    private sealed record ComboPayloadRow(
        Guid MissionId,
        string? MissionCode,
        string RawPayloadJson,
        string DecisionsPayloadJson);

    private sealed record LegacyHealthObservationRow(
        Guid Id,
        Guid MissionId,
        string? MissionCode,
        Guid? SurveyOrderId,
        Guid? FarmBaseMapVersionId,
        int? VersionNumber,
        decimal? DetectionConfidence,
        string? MatchingParametersJson,
        DateTimeOffset CreatedAt);

    private sealed record ComboDecisionsPayload(
        IReadOnlyList<ComboFindingDecisionItem>? FindingDecisions);

    private sealed record ComboFindingDecisionItem(
        Guid FindingId,
        string Decision,
        string? Reason,
        IReadOnlyList<Guid>? EvidenceMediaIds,
        Guid? ReviewedPlantProfileId);

    internal static async Task<List<PlantLifecycleDiseaseVersionDto>> LoadAsync(
        PlantsDbContext dbContext,
        Guid tenantId,
        Guid farmId,
        Guid[] lineagePlantIds,
        Guid[] lineageProfileIds,
        bool canReadInternal,
        IReadOnlyDictionary<Guid, PlantLifecycleLineage.ReleasedV3MapRow> releasedByMapId,
        CancellationToken cancellationToken)
    {
        var result = new List<PlantLifecycleDiseaseVersionDto>();

        if (lineageProfileIds.Length > 0)
        {
            await AppendV3HistoryAsync(
                dbContext, tenantId, farmId, lineageProfileIds, canReadInternal, releasedByMapId, result, cancellationToken);
        }

        await AppendLegacyHistoryAsync(
            dbContext, farmId, lineagePlantIds, canReadInternal, result, cancellationToken);

        return result
            .OrderBy(v => v.VersionNumber ?? int.MaxValue)
            .ThenBy(v => v.RecordedAt ?? DateTimeOffset.MaxValue)
            .ToList();
    }

    private static async Task AppendV3HistoryAsync(
        PlantsDbContext dbContext,
        Guid tenantId,
        Guid farmId,
        Guid[] lineageProfileIds,
        bool canReadInternal,
        IReadOnlyDictionary<Guid, PlantLifecycleLineage.ReleasedV3MapRow> releasedByMapId,
        List<PlantLifecycleDiseaseVersionDto> result,
        CancellationToken cancellationToken)
    {
        var lineageProfileSet = lineageProfileIds.ToHashSet();

        var v3Versions = await dbContext.Database.SqlQuery<V3ApprovedVersionRow>($"""
            SELECT a.id AS "ApprovalId",
                   a.survey_order_id AS "SurveyOrderId",
                   a.farm_base_map_version_id AS "FarmBaseMapVersionId",
                   fm.version_number AS "VersionNumber",
                   a.mission_id AS "MappingMissionId",
                   dm.mission_code AS "MappingMissionCode",
                   a.pole_count_snapshot_id AS "PoleCountSnapshotId",
                   a.service_code AS "ServiceCode",
                   a.screens_disease AS "ScreensDisease",
                   a.combo_batch_id AS "ComboBatchId",
                   a.combo_review_revision_id AS "ComboReviewRevisionId",
                   a.combo_review_fingerprint AS "ComboReviewFingerprint",
                   a.reviewed_at AS "ReviewedAt",
                   r.id AS "ReleaseId",
                   r.published_at AS "PublishedAt",
                   r.media_ids AS "ReleasedMediaIds",
                   EXISTS (
                       SELECT 1
                       FROM survey.quality_refund_cases qrc
                       WHERE qrc.v3_publication_id = r.id
                         AND qrc.status = 'Refunded'
                   ) AS "IsRefunded"
            FROM survey.survey_internal_approved_result_revisions a
            JOIN farm.farm_base_map_versions fm ON fm.id = a.farm_base_map_version_id
                AND fm.source_survey_order_id = a.survey_order_id
                AND fm.tenant_id = a.tenant_id AND fm.farm_id = a.farm_id
            JOIN survey.survey_orders o ON o.id = a.survey_order_id
                AND o.tenant_id = a.tenant_id AND o.farm_id = a.farm_id
            LEFT JOIN mission.drone_missions dm ON dm.id = a.mission_id
            LEFT JOIN survey.v3_survey_releases r ON r.survey_order_id = a.survey_order_id
                AND r.approval_id = a.id
                AND r.tenant_id = a.tenant_id
                AND r.farm_id = a.farm_id
            WHERE a.tenant_id = {tenantId}
              AND a.farm_id = {farmId}
              AND a.is_current = true
              AND o.scope = 'V3'::system.contract_scope
              AND o.status <> 'CANCELLED'
              AND fm.status IN ('INTERNAL_APPROVED', 'PUBLISHED', 'SUPERSEDED')
              AND EXISTS (
                  SELECT 1
                  FROM survey.survey_order_pole_count_snapshot_items i
                  WHERE i.snapshot_id = a.pole_count_snapshot_id
                    AND i.tenant_id = a.tenant_id
                    AND i.farm_id = a.farm_id
                    AND i.is_accepted
                    AND i.is_strictly_in_boundary
                    AND i.plant_profile_id = ANY({lineageProfileIds})
              )
            ORDER BY fm.version_number ASC, COALESCE(r.published_at, a.reviewed_at) ASC
            """).ToListAsync(cancellationToken);

        foreach (var v in v3Versions)
        {
            if (!canReadInternal &&
                (!v.ReleaseId.HasValue || v.IsRefunded || !releasedByMapId.ContainsKey(v.FarmBaseMapVersionId)))
            {
                continue;
            }

            var recordedAt = v.PublishedAt ?? v.ReviewedAt;

            if (!v.ScreensDisease)
            {
                result.Add(new PlantLifecycleDiseaseVersionDto(
                    FarmBaseMapVersionId: v.FarmBaseMapVersionId,
                    VersionNumber: v.VersionNumber,
                    SurveyOrderId: v.SurveyOrderId,
                    MissionId: v.MappingMissionId,
                    MissionCode: v.MappingMissionCode,
                    Scope: "V3",
                    ServiceCode: v.ServiceCode,
                    AssessmentStatus: "NOT_ASSESSED",
                    RecordedAt: recordedAt,
                    Findings: []));
                continue;
            }

            if (v.ComboBatchId is not Guid batchId ||
                v.ComboReviewRevisionId is not Guid reviewId ||
                string.IsNullOrWhiteSpace(v.ComboReviewFingerprint))
            {
                continue;
            }

            var comboPayload = await dbContext.Database.SqlQuery<ComboPayloadRow>($"""
                SELECT cb.mission_id AS "MissionId",
                       dm.mission_code AS "MissionCode",
                       cb.raw_payload::text AS "RawPayloadJson",
                       cr.decisions_payload::text AS "DecisionsPayloadJson"
                FROM survey.survey_combo_import_batches cb
                JOIN survey.survey_combo_review_revisions cr ON cr.id = {reviewId}
                    AND cr.combo_batch_id = cb.id
                    AND cr.survey_order_id = cb.survey_order_id
                    AND cr.tenant_id = cb.tenant_id
                    AND cr.farm_id = cb.farm_id
                    AND cr.outcome = 'Approved'
                    AND cr.decision_fingerprint = {v.ComboReviewFingerprint}
                LEFT JOIN mission.drone_missions dm ON dm.id = cb.mission_id
                WHERE cb.id = {batchId}
                  AND cb.survey_order_id = {v.SurveyOrderId}
                  AND cb.tenant_id = {tenantId}
                  AND cb.farm_id = {farmId}
                """).SingleOrDefaultAsync(cancellationToken);

            if (comboPayload is null)
                continue;

            var findings = ExtractAcceptedFindings(
                comboPayload.RawPayloadJson,
                comboPayload.DecisionsPayloadJson,
                lineageProfileSet,
                canReadInternal,
                v.ReleasedMediaIds);

            if (findings is null)
                continue;

            result.Add(new PlantLifecycleDiseaseVersionDto(
                FarmBaseMapVersionId: v.FarmBaseMapVersionId,
                VersionNumber: v.VersionNumber,
                SurveyOrderId: v.SurveyOrderId,
                MissionId: comboPayload.MissionId,
                MissionCode: comboPayload.MissionCode ?? v.MappingMissionCode,
                Scope: "V3",
                ServiceCode: v.ServiceCode,
                AssessmentStatus: findings.Count > 0 ? "DISEASE_DETECTED" : "NO_DISEASE_DETECTED",
                RecordedAt: recordedAt,
                Findings: findings));
        }
    }

    private static List<PlantLifecycleDiseaseFindingDto>? ExtractAcceptedFindings(
        string rawPayloadJson,
        string decisionsPayloadJson,
        HashSet<Guid> lineageProfileSet,
        bool canReadInternal,
        Guid[]? releasedMediaIds)
    {
        var source = JsonSerializer.Deserialize<ComboAnalysisReadyV1>(rawPayloadJson, JsonOptions);
        var decisions = JsonSerializer.Deserialize<ComboDecisionsPayload>(decisionsPayloadJson, JsonOptions);
        if (source is null || decisions?.FindingDecisions is null)
            return null;

        var acceptedByFindingId = decisions.FindingDecisions
            .Where(d => string.Equals(d.Decision, "Accept", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(d => d.FindingId);

        var releasedMediaSet = releasedMediaIds is { Length: > 0 }
            ? releasedMediaIds.ToHashSet()
            : null;

        var findings = new List<PlantLifecycleDiseaseFindingDto>();
        foreach (var f in source.Findings)
        {
            if (!acceptedByFindingId.TryGetValue(f.FindingId, out var decision))
                continue;

            var effectiveProfileId = decision.ReviewedPlantProfileId ?? f.PlantProfileId;
            if (effectiveProfileId is not Guid pid || !lineageProfileSet.Contains(pid))
                continue;

            var media = f.EvidenceMedia
                .Where(m => m.Role is "crop_image" or "annotated_image" or "source_image")
                .Where(m => canReadInternal || releasedMediaSet is null || releasedMediaSet.Contains(m.MediaAssetId))
                .OrderBy(m => m.Role switch { "crop_image" => 0, "annotated_image" => 1, _ => 2 })
                .DistinctBy(m => m.MediaAssetId)
                .ToArray();
            var mediaIds = media.Select(m => m.MediaAssetId).ToArray();

            findings.Add(new PlantLifecycleDiseaseFindingDto(
                FindingId: f.FindingId,
                SuspectedClassCode: f.SuspectedClassCode,
                Confidence: f.Confidence,
                Uncertainty: f.Uncertainty,
                Limitations: f.Limitations,
                ObservedAt: f.ObservedAt,
                EvidenceMediaIds: mediaIds,
                Notes: decision.Reason,
                EvidenceMedia: media));
        }

        return findings;
    }

    private static async Task AppendLegacyHistoryAsync(
        PlantsDbContext dbContext,
        Guid farmId,
        Guid[] lineagePlantIds,
        bool canReadInternal,
        List<PlantLifecycleDiseaseVersionDto> result,
        CancellationToken cancellationToken)
    {
        var legacyObs = await dbContext.Database.SqlQuery<LegacyHealthObservationRow>($"""
            SELECT obs.id AS "Id",
                   obs.mission_id AS "MissionId",
                   dm.mission_code AS "MissionCode",
                   dm.survey_order_id AS "SurveyOrderId",
                   fm.id AS "FarmBaseMapVersionId",
                   fm.version_number AS "VersionNumber",
                   obs.detection_confidence AS "DetectionConfidence",
                   obs.matching_parameters::text AS "MatchingParametersJson",
                   obs.created_at AS "CreatedAt"
            FROM mission.mission_plant_observations obs
            JOIN mission.drone_missions dm ON dm.id = obs.mission_id
            LEFT JOIN survey.survey_orders o ON o.id = dm.survey_order_id
            LEFT JOIN farm.farm_base_map_versions fm ON fm.source_mission_id = dm.id AND fm.farm_id = obs.farm_id
            WHERE obs.farm_id = {farmId}
              AND COALESCE(obs.resolved_plant_id, obs.suggested_plant_id) = ANY({lineagePlantIds})
              AND obs.review_status::text <> 'REJECTED'
              AND dm.capture_attempt_id IS NULL
              AND (o.id IS NULL OR (o.scope = 'LEGACY'::system.contract_scope AND o.status <> 'CANCELLED'))
              AND (
                  {canReadInternal}
                  OR (fm.id IS NOT NULL AND fm.status IN ('PUBLISHED', 'SUPERSEDED'))
                  OR (fm.id IS NULL AND (o.id IS NULL OR o.status = 'COMPLETED'))
              )
            ORDER BY obs.created_at ASC, obs.id ASC
            """).ToListAsync(cancellationToken);

        foreach (var group in legacyObs.GroupBy(o => (o.FarmBaseMapVersionId, o.VersionNumber, o.SurveyOrderId, o.MissionId, o.MissionCode)))
        {
            var findings = group.Select(obs =>
            {
                var (className, mediaIds) = ParseLegacyObservationMetadata(obs.MatchingParametersJson);
                return new PlantLifecycleDiseaseFindingDto(
                    FindingId: obs.Id,
                    SuspectedClassCode: className,
                    Confidence: obs.DetectionConfidence ?? 0m,
                    Uncertainty: null,
                    Limitations: [],
                    ObservedAt: obs.CreatedAt,
                    EvidenceMediaIds: mediaIds,
                    Notes: null);
            }).ToList();

            result.Add(new PlantLifecycleDiseaseVersionDto(
                FarmBaseMapVersionId: group.Key.FarmBaseMapVersionId,
                VersionNumber: group.Key.VersionNumber,
                SurveyOrderId: group.Key.SurveyOrderId,
                MissionId: group.Key.MissionId,
                MissionCode: group.Key.MissionCode,
                Scope: "LEGACY",
                ServiceCode: "LEGACY_PLANT_HEALTH",
                AssessmentStatus: findings.Count > 0 ? "DISEASE_DETECTED" : "NO_DISEASE_DETECTED",
                RecordedAt: group.Max(o => o.CreatedAt),
                Findings: findings));
        }
    }

    private static (string ClassName, IReadOnlyList<Guid> MediaIds) ParseLegacyObservationMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return ("Unknown", []);

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ("Unknown", []);

            var className = root.TryGetProperty("class_name", out var cls) && cls.ValueKind == JsonValueKind.String
                ? cls.GetString() ?? "Unknown"
                : "Unknown";

            var mediaIds = new List<Guid>(2);
            foreach (var propName in new[] { "crop_media_id", "annotated_media_id" })
            {
                if (root.TryGetProperty(propName, out var prop) &&
                    prop.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(prop.GetString(), out var mediaId) &&
                    !mediaIds.Contains(mediaId))
                {
                    mediaIds.Add(mediaId);
                }
            }

            return (className, mediaIds);
        }
        catch (JsonException)
        {
            return ("Unknown", []);
        }
    }
}
