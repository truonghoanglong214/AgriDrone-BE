using System.Text.Json;
using AgriDrone.IntegrationContracts.Health;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class V3OwnerSurveyResults(
    AgriDroneSchemaDbContext db, IV3ResultReleaseProofReader releases, IObjectStorage storage)
    : IV3OwnerSurveyResults
{
    private sealed record ReleasedImage(Guid MediaId, bool IsAlbumImage, string StorageKey);
    private sealed record ReviewedCombo(Guid MissionId, V3ReviewedComboFindings Findings);

    public async Task<IReadOnlyList<V3OwnerSurveySummary>?> GetHistoryAsync(
        Guid tenantId, Guid farmId, CancellationToken cancellationToken)
    {
        if (!await FarmAvailableAsync(tenantId, farmId, cancellationToken))
            return null;

        var rows = await db.Database.SqlQuery<string>($"""
            SELECT r.proof::text AS "Value"
            FROM survey.v3_survey_releases r
            WHERE r.tenant_id = {tenantId} AND r.farm_id = {farmId}
              AND NOT EXISTS (SELECT 1 FROM survey.quality_refund_cases c
                  WHERE c.v3_publication_id = r.id AND c.status = 'Refunded')
            ORDER BY r.published_at DESC, r.id DESC
            """).ToListAsync(cancellationToken);
        return rows.Select(json => Summary(JsonSerializer.Deserialize<V3ResultReleaseProof>(json)!)).ToArray();
    }

    public async Task<V3OwnerSurveyResult?> GetAsync(Guid tenantId, Guid orderId, CancellationToken cancellationToken)
    {
        var proof = await ReadVisibleProofAsync(tenantId, orderId, cancellationToken);
        if (proof is null)
            return null;

        var approval = await ReadApprovalAsync(proof, cancellationToken);
        if (approval is null)
            return null;

        var poles = await ReadPolesAsync(proof, approval.PoleCountSnapshotId, cancellationToken);
        var boundary = await db.Database.SqlQuery<string>($"""
            SELECT ST_AsGeoJSON(geometry) AS "Value" FROM farm.farm_boundaries
            WHERE id = {approval.FarmBoundaryVersionId} AND tenant_id = {tenantId} AND farm_id = {proof.FarmId}
            """).SingleOrDefaultAsync(cancellationToken);
        var combo = proof.ScreensDisease ? await ReadReviewedComboAsync(proof, approval, cancellationToken) : null;
        if (proof.ScreensDisease && combo is null)
            return null;

        var poleIds = poles.Select(pole => pole.PlantProfileId).ToHashSet();
        var images = await ReadImagesAsync(proof, null, combo?.MissionId,
            combo is null ? [] : DerivedImageIds(combo.Findings, poleIds), cancellationToken);

        IReadOnlyList<V3OwnerSurveyFinding> findings = [];
        IReadOnlyList<V3OwnerSurveyZone> zones = [];
        if (combo is not null)
        {
            var reviewed = combo.Findings;
            var releasedImageIds = images.Select(image => image.MediaId).ToHashSet();
            findings = reviewed.AcceptedFindings(poleIds)
                .Select(x => new V3OwnerSurveyFinding(x.Finding.FindingId, x.PlantProfileId, x.Finding.Position,
                    x.Finding.ObservedAt, x.Finding.SuspectedClassCode, x.Finding.Confidence, x.Finding.Uncertainty,
                    x.Finding.Limitations)
                {
                    EvidenceMediaIds = V3ReviewedComboFindings.ReadEvidenceMediaIds(x.Finding, releasedImageIds),
                    EvidenceMedia = V3ReviewedComboFindings.ReadEvidenceMedia(x.Finding, releasedImageIds)
                }).ToArray();

            var approvedZones = reviewed.Decisions.ZoneDecisions
                .Where(z => z.Decision is SurveyComboReviewRevision.ZoneDecisionApprove or SurveyComboReviewRevision.ZoneDecisionAdjust)
                .ToDictionary(z => z.SourceProposalId, StringComparer.Ordinal);
            zones = reviewed.Source.DiseaseZones.Where(z => approvedZones.ContainsKey(z.SourceProposalId))
                .Select(z =>
                {
                    var decision = approvedZones[z.SourceProposalId];
                    return new V3OwnerSurveyZone(z.SourceProposalId, z.SuspectedClassCode,
                        decision.ReviewedGeometry ?? z.Geometry,
                        (decision.ReviewedFindingIds ?? z.Memberships.Select(m => m.FindingId).ToArray())
                            .Where(reviewed.AcceptedDecisions.ContainsKey).ToArray(),
                        decision.SelectedGuidanceId, decision.SelectedGuidanceVersionNumber);
                }).ToArray();
        }

        var count = await db.Set<SurveyInvoiceRevision>().AsNoTracking()
            .Where(i => i.Id == proof.InvoiceRevisionId && i.SurveyOrderId == orderId &&
                i.EvidenceFingerprint == proof.InvoiceFingerprint)
            .Select(i => i.VerifiedBillablePoleCount).SingleAsync(cancellationToken);
        var guides = await ReadApprovedGuidesAsync(proof, findings, zones, cancellationToken);
        return new V3OwnerSurveyResult(Summary(proof), count, boundary, poles, approval.HealthAssessmentStatus,
            approval.LimitationNotice, findings, zones,
            images.Where(image => image.IsAlbumImage).Select(image => image.MediaId).ToArray())
        {
            Guides = guides
        };
    }

    private async Task<IReadOnlyList<V3OwnerSurveyGuide>> ReadApprovedGuidesAsync(
        V3ResultReleaseProof proof, IReadOnlyList<V3OwnerSurveyFinding> findings, IReadOnlyList<V3OwnerSurveyZone> zones,
        CancellationToken cancellationToken)
    {
        if (!proof.ScreensDisease || (findings.Count == 0 && zones.Count == 0) || !db.Database.IsRelational())
            return [];

        var selectedIds = zones.Where(z => z.GuidanceId is Guid).Select(z => z.GuidanceId!.Value).Distinct().ToArray();
        var classCodes = findings.Select(f => ComboAnalysisV1Values.NormalizeSuspectedClassCode(f.SuspectedClassCode))
            .Concat(zones.Select(z => ComboAnalysisV1Values.NormalizeSuspectedClassCode(z.SuspectedClassCode)))
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (selectedIds.Length == 0 && classCodes.Length == 0)
            return [];

        return await db.Database.SqlQuery<V3OwnerSurveyGuide>($"""
            SELECT g.id AS "GuidanceId", g.code AS "Code", g.version_number AS "VersionNumber",
                UPPER(g.suspected_class_code) AS "SuspectedClassCode",
                g.source_title AS "SourceTitle", g.source_reference AS "SourceReference",
                g.guidance_text AS "GuidanceText"
            FROM plant.sourced_guidance g
            JOIN plant.plant_conditions c ON c.code = UPPER(g.suspected_class_code)
            WHERE (g.id = ANY({selectedIds}::uuid[]))
               OR (c.is_active = TRUE
                   AND (c.plant_health_label_kind = 'SuspectedDisease'
                       OR (c.plant_health_label_kind = 'ConfusingNonDisease' AND c.code = {PlantHealthV4Values.SunburnClassCode}))
                   AND g.status = 'Active'
                   AND g.effective_from <= {proof.PublishedAt}
                   AND (g.effective_to IS NULL OR {proof.PublishedAt} < g.effective_to)
                   AND UPPER(g.suspected_class_code) = ANY({classCodes}))
            ORDER BY UPPER(g.suspected_class_code), g.code, g.version_number DESC
            """).ToListAsync(cancellationToken);
    }

    public async Task<V3OwnerSurveyComparison?> CompareAsync(
        Guid tenantId, Guid farmId, Guid fromOrderId, Guid toOrderId, CancellationToken cancellationToken)
    {
        var from = await GetAsync(tenantId, fromOrderId, cancellationToken);
        var to = await GetAsync(tenantId, toOrderId, cancellationToken);
        if (from is null || to is null || from.Summary.FarmId != farmId || to.Summary.FarmId != farmId)
            return null;

        // Ensure chronological order
        if (from.Summary.PublishedAt > to.Summary.PublishedAt)
            (from, to) = (to, from);

        var fromBaseline = from.Summary.BaselineMapVersionId != Guid.Empty
            ? from.Summary.BaselineMapVersionId
            : from.Summary.MapVersionId;
        var toBaseline = to.Summary.BaselineMapVersionId != Guid.Empty
            ? to.Summary.BaselineMapVersionId
            : to.Summary.MapVersionId;

        if (fromBaseline != toBaseline)
        {
            return new V3OwnerSurveyComparison(
                from.Summary, to.Summary, [], [], [], [],
                IsCompatible: false,
                CompatibilityReason: "BASEMAP_BASELINE_MISMATCH: Surveys are anchored to different baseline map versions.",
                IsDiseaseComparisonSupported: false,
                DiseaseIncompatibilityReason: "BASEMAP_BASELINE_MISMATCH");
        }

        var previous = from.Poles.ToDictionary(p => p.PlantProfileId);
        var current = to.Poles.ToDictionary(p => p.PlantProfileId);
        var added = to.Poles.Where(p => !previous.ContainsKey(p.PlantProfileId)).ToArray();
        var missing = from.Poles.Where(p => !current.ContainsKey(p.PlantProfileId)).ToArray();
        var changed = to.Poles.Where(p => previous.TryGetValue(p.PlantProfileId, out var old) && old != p)
            .Select(p => new V3OwnerSurveyPoleChange(previous[p.PlantProfileId], p)).ToArray();

        var isDiseaseSupported =
            from.Summary.ServiceCode == SurveyInternalApprovedResultRevision.ServiceCombo &&
            to.Summary.ServiceCode == SurveyInternalApprovedResultRevision.ServiceCombo;
        var diseaseIncompatibilityReason = isDiseaseSupported
            ? null
            : "DISEASE_COMPARISON_REQUIRES_BOTH_COMBO: Disease comparison is only supported between COMBO surveys (MAP carries no disease observations).";

        var health = new List<V3OwnerSurveyHealthChange>();
        // MAP carries no health observation, so a MAP comparison cannot clear a COMBO finding.
        if (isDiseaseSupported)
        {
            var fromClasses = SuspectedClasses(from.Findings);
            var toClasses = SuspectedClasses(to.Findings);
            foreach (var id in previous.Keys.Intersect(current.Keys).Order())
            {
                var before = fromClasses.GetValueOrDefault(id, []);
                var after = toClasses.GetValueOrDefault(id, []);
                if (!before.SequenceEqual(after))
                    health.Add(new V3OwnerSurveyHealthChange(id, before, after));
            }
        }

        return new V3OwnerSurveyComparison(
            from.Summary, to.Summary, added, missing, changed, health,
            IsCompatible: true,
            CompatibilityReason: "COMPATIBLE",
            IsDiseaseComparisonSupported: isDiseaseSupported,
            DiseaseIncompatibilityReason: diseaseIncompatibilityReason);
    }

    public async Task<Uri?> GetImageAsync(
        Guid tenantId, Guid orderId, Guid mediaId, CancellationToken cancellationToken)
    {
        var proof = await ReadVisibleProofAsync(tenantId, orderId, cancellationToken);
        if (proof is null)
            return null;

        var images = await ReadImagesAsync(proof, mediaId, null, [], cancellationToken);
        var image = images.SingleOrDefault();
        if (image is null && proof.ScreensDisease &&
            await ReadApprovalAsync(proof, cancellationToken) is { } approval &&
            await ReadReviewedComboAsync(proof, approval, cancellationToken) is { } combo)
        {
            var poles = await ReadPolesAsync(proof, approval.PoleCountSnapshotId, cancellationToken);
            var poleIds = poles.Select(pole => pole.PlantProfileId).ToHashSet();
            if (DerivedImageIds(combo.Findings, poleIds).Contains(mediaId))
            {
                images = await ReadImagesAsync(proof, mediaId, combo.MissionId, [mediaId], cancellationToken);
                image = images.SingleOrDefault();
            }
        }

        return image is null ? null :
            await storage.CreateDownloadUriAsync(image.StorageKey, TimeSpan.FromMinutes(2), cancellationToken);
    }

    private Task<SurveyInternalApprovedResultRevision?> ReadApprovalAsync(
        V3ResultReleaseProof proof, CancellationToken cancellationToken) =>
        db.Set<SurveyInternalApprovedResultRevision>().AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == proof.ApprovedResultRevisionId &&
                a.SurveyOrderId == proof.OrderId && a.TenantId == proof.TenantId && a.FarmId == proof.FarmId &&
                a.EvidenceFingerprint == proof.ApprovedResultFingerprint, cancellationToken);

    private async Task<ReviewedCombo?> ReadReviewedComboAsync(
        V3ResultReleaseProof proof, SurveyInternalApprovedResultRevision approval, CancellationToken cancellationToken)
    {
        if (approval.ComboBatchId is not Guid batchId || approval.ComboReviewRevisionId != proof.ComboReviewRevisionId)
            return null;

        var batch = await db.Set<SurveyComboImportBatch>().AsNoTracking()
            .SingleOrDefaultAsync(b => b.Id == batchId && b.SurveyOrderId == proof.OrderId &&
                b.TenantId == proof.TenantId && b.FarmId == proof.FarmId, cancellationToken);
        if (batch is null)
            return null;

        var reviewed = await V3ReviewedComboFindings.ReadAsync(db, approval, batch, cancellationToken);
        return reviewed is null ? null : new ReviewedCombo(batch.MissionId, reviewed);
    }

    private static Guid[] DerivedImageIds(V3ReviewedComboFindings reviewed, IReadOnlySet<Guid> poleIds) =>
        reviewed.AcceptedFindings(poleIds)
            .SelectMany(item => item.Finding.EvidenceMedia)
            .Where(V3ReviewedComboFindings.IsDerivedImage)
            .Select(media => media.MediaAssetId).Distinct().ToArray();

    private Task<List<ReleasedImage>> ReadImagesAsync(
        V3ResultReleaseProof proof, Guid? mediaId, Guid? evidenceMissionId, Guid[] evidenceIds,
        CancellationToken cancellationToken) =>
        db.Database.SqlQuery<ReleasedImage>($"""
            SELECT a.id AS "MediaId", a.url AS "StorageKey",
                (a.id = ANY(r.media_ids) AND EXISTS (
                    SELECT 1 FROM mission.mission_media mm
                    WHERE mm.media_id = a.id AND mm.media_role IN ('RAW_IMAGE', 'PROCESSED_IMAGE', 'THUMBNAIL')
                )) AS "IsAlbumImage"
            FROM survey.v3_survey_releases r
            JOIN media.media_assets a ON a.id = ANY(r.media_ids || {evidenceIds}::uuid[])
                AND a.tenant_id = r.tenant_id AND a.farm_id = r.farm_id
            WHERE r.id = {proof.PublicationId} AND r.survey_order_id = {proof.OrderId}
              AND r.tenant_id = {proof.TenantId} AND r.farm_id = {proof.FarmId}
              AND r.approval_id = {proof.ApprovedResultRevisionId}
              AND ({mediaId}::uuid IS NULL OR a.id = {mediaId}::uuid)
              AND a.deleted_at IS NULL AND a.storage_status = 'ACTIVE'
              AND a.mime_type IN ('image/jpeg', 'image/png', 'image/tiff')
              AND NOT EXISTS (SELECT 1 FROM survey.quality_refund_cases c
                  WHERE c.v3_publication_id = r.id AND c.status = 'Refunded')
              AND (a.id = ANY(r.media_ids) OR (
                  a.created_at <= r.published_at AND EXISTS (
                      SELECT 1 FROM mission.mission_media mm
                      JOIN mission.drone_missions m ON m.id = mm.mission_id
                      WHERE mm.mission_id = {evidenceMissionId}::uuid AND mm.media_id = a.id
                        AND mm.media_role = 'OTHER' AND mm.created_at <= r.published_at
                        AND m.survey_order_id = r.survey_order_id
                        AND m.tenant_id = r.tenant_id AND m.farm_id = r.farm_id
                  )))
            ORDER BY a.id
            """).ToListAsync(cancellationToken);

    private async Task<V3ResultReleaseProof?> ReadVisibleProofAsync(
        Guid tenantId, Guid orderId, CancellationToken cancellationToken)
    {
        var proof = await releases.GetByOrderIdAsync(tenantId, orderId, cancellationToken);
        return proof is not null && proof.OrderId == orderId && proof.AllowsOwnerActiveAccess(tenantId, proof.FarmId) &&
            await FarmAvailableAsync(tenantId, proof.FarmId, cancellationToken)
            ? proof
            : null;
    }

    private Task<bool> FarmAvailableAsync(Guid tenantId, Guid farmId, CancellationToken cancellationToken) =>
        db.Set<Farm>().AsNoTracking().AnyAsync(f => f.Id == farmId && f.TenantId == tenantId &&
            f.Status == GeneralStatus.Active && f.DeletedAt == null, cancellationToken);

    private async Task<IReadOnlyList<V3OwnerSurveyPole>> ReadPolesAsync(
        V3ResultReleaseProof proof, Guid snapshotId, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<V3OwnerSurveyPole>($"""
            SELECT DISTINCT ON (i.plant_profile_id)
                i.plant_profile_id AS "PlantProfileId", p.plant_code AS "PlantCode",
                ST_X(i.effective_position) AS "Longitude", ST_Y(i.effective_position) AS "Latitude",
                i.effective_row_index AS "Row", i.effective_column_index AS "Column"
            FROM survey.survey_order_pole_count_snapshot_items i
            JOIN plant.plants p ON p.plant_profile_id = i.plant_profile_id AND p.farm_id = i.farm_id
            WHERE i.snapshot_id = {snapshotId} AND i.tenant_id = {proof.TenantId} AND i.farm_id = {proof.FarmId}
              AND i.is_accepted AND i.is_strictly_in_boundary AND p.created_at <= {proof.PublishedAt}
            ORDER BY i.plant_profile_id, p.created_at DESC, p.id, i.id
            """).ToListAsync(cancellationToken);

    private static V3OwnerSurveySummary Summary(V3ResultReleaseProof proof) =>
        new(proof.OrderId, proof.PublicationId, proof.FarmId, proof.ServiceCode,
            proof.FarmBaseMapVersionId, proof.BaselineMapVersionId, proof.PublishedAt, proof.ClaimDeadlineExclusiveUtc);

    private static Dictionary<Guid, string[]> SuspectedClasses(IReadOnlyList<V3OwnerSurveyFinding> findings) =>
        findings.GroupBy(f => f.PlantProfileId).ToDictionary(g => g.Key,
            g => g.Select(f => f.SuspectedClassCode).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
}
