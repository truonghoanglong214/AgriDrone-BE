using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgriDrone.IntegrationContracts.Health;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.Missions;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.SharedKernel.Application;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal interface IMissionDiseaseJobProcessor
{
    Task<Result<PreparedDiseaseDetectionContext>> PrepareContextAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        CancellationToken cancellationToken);

    Task<(bool Handled, string? Error)> ExecuteJobAsync(
        MissionImageJob job,
        Guid runId,
        CancellationToken cancellationToken);

    Task<DiseaseDetectionProgress?> GetProgressAsync(
        Guid missionId,
        CancellationToken cancellationToken);
}

internal sealed record PreparedDiseaseDetectionContext(
    DroneMission Mission,
    CaptureMapRef CaptureMap,
    V3ComboInferenceContext? V3Context,
    List<MissionMedia> MediaList,
    List<MetashapeTaskImageItem>? ImageItems,
    HashSet<string>? ExpectedKeys);

internal sealed record CaptureMapRef(Guid BoundaryId, Guid BaseMapId);

internal sealed record ComboApprovalRow(Guid Id, Guid ManifestId, string ManifestHash, Guid ProcessingJobId);

internal sealed record FrozenManifestFileRow(Guid MediaAssetId, string Sha256, long SizeBytes, string MediaRole);

internal sealed record ComboInferencePolicy(
    Guid ModelVersionId,
    string Version,
    double Confidence,
    double ClusterRadiusMeters,
    double BufferMeters,
    int MinClusterTrees = MissionDiseaseJobProcessor.DefaultMinClusterTrees,
    double BoundaryReviewThresholdMeters = ComboInferencePolicyHelper.DefaultBoundaryReviewThresholdMeters,
    double MaxSnapDistanceMeters = ComboInferencePolicyHelper.DefaultMaxSnapDistanceMeters,
    double MatchingToleranceMeters = ComboInferencePolicyHelper.DefaultMatchingToleranceMeters,
    double CrossTrackToleranceMeters = ComboInferencePolicyHelper.DefaultCrossTrackToleranceMeters,
    double CameraOffsetMeters = ComboInferencePolicyHelper.DefaultCameraOffsetMeters,
    double CameraMountAngleDeg = ComboInferencePolicyHelper.DefaultCameraMountAngleDeg,
    double TurnAngleThresholdDeg = ComboInferencePolicyHelper.DefaultTurnAngleThresholdDeg,
    double RowProgressTolerance = ComboInferencePolicyHelper.DefaultRowProgressTolerance,
    bool EnableDirectionalMatching = ComboInferencePolicyHelper.DefaultEnableDirectionalMatching,
    bool PreferTelemetryPosition = ComboInferencePolicyHelper.DefaultPreferTelemetryPosition,
    double TelemetryTimeOffsetSeconds = ComboInferencePolicyHelper.DefaultTelemetryTimeOffsetSeconds);

internal sealed record V3ComboInferenceContext(
    Guid OrderId,
    Guid AttemptId,
    Guid? MappingSourceAttemptId,
    ComboApprovalRow Approval,
    List<FrozenManifestFileRow> FrozenFiles,
    Guid SnapshotId,
    Guid MappingBatchId,
    MappingKind MappingKind,
    CaptureMapRef CaptureMap,
    ComboInferencePolicy Policy);

internal sealed class MissionDiseaseJobProcessor(
    IDroneMissionRepository missionRepository,
    IMissionDiseaseJobDataAccess dataAccess,
    IMetashapeService metashapeService,
    IObjectStorage objectStorage,
    TimeProvider timeProvider,
    ILogger<MissionDiseaseJobProcessor> logger) : IMissionDiseaseJobProcessor
{
    internal sealed record PlantMatchTarget(
        Guid? PlantId,
        string? PlantCode,
        double Latitude,
        double Longitude,
        int? RowIndex,
        int? ColumnIndex,
        Guid? PlantProfileId,
        Guid? MappingCandidateId = null,
        Guid? SourceCandidateId = null);

    internal sealed record PoleMatchOutcome(
        bool IsWithinThreshold,
        Guid? MatchedPlantId,
        Guid? PlantProfileId,
        Guid? MappingCandidateId,
        Guid? MappingCandidateRecordId,
        string? PlantCode,
        int? Row,
        int? Col,
        double? DistanceM,
        decimal? MatchConf);

    private static readonly Guid ComboAnalysisNamespace = new("e2c56a81-79b8-4e1b-93f4-3d0cf3b12345");

    public async Task<Result<PreparedDiseaseDetectionContext>> PrepareContextAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        CancellationToken cancellationToken)
    {
        var mission = await missionRepository.GetByIdAsync(missionId, tenantId, farmId, cancellationToken);
        if (mission is null)
        {
            return Result.Failure<PreparedDiseaseDetectionContext>(MissionError.NotFound(missionId));
        }

        if (mission.SurveyOrderId is not Guid orderId)
        {
            return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                "DetectDiseases.OrderRequired", "An Order-bound Mission is required for disease detection."));
        }

        CaptureMapRef? captureMap;
        V3ComboInferenceContext? v3Context = null;

        if (mission.Purpose == MissionPurpose.Capture)
        {
            var v3Result = await PrepareV3ComboContextAsync(
                tenantId, farmId, mission, orderId, cancellationToken);
            if (v3Result.IsFailure)
            {
                return Result.Failure<PreparedDiseaseDetectionContext>(v3Result.Error);
            }

            v3Context = v3Result.Value;
            captureMap = v3Context.CaptureMap;
        }
        else if (mission.Purpose == MissionPurpose.PlantHealth)
        {
            captureMap = await dataAccess.GetPlantHealthCaptureMapAsync(
                tenantId, farmId, mission.FarmBoundaryVersionId, mission.SourceMapVersionId, cancellationToken);

            if (captureMap is null)
            {
                return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                    "DetectDiseases.CaptureMapRequired", "The Mission must reference its published capture base map and approved boundary."));
            }
        }
        else
        {
            return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                "DetectDiseases.InvalidPurpose", "Mission purpose must be Capture (COMBO) or PlantHealth."));
        }

        List<MissionMedia> mediaList;
        HashSet<string>? expectedKeys = null;

        if (v3Context is not null)
        {
            var frozenAssetIds = v3Context.FrozenFiles.Select(f => f.MediaAssetId).ToHashSet();

            mediaList = await dataAccess.ListActiveMissionMediaAsync(missionId, frozenAssetIds, cancellationToken);

            if (mediaList.Count != v3Context.FrozenFiles.Count)
            {
                return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                    "DetectDiseases.MediaMismatch", "Active mission media assets do not match frozen manifest file count."));
            }

            var frozenMap = v3Context.FrozenFiles.ToDictionary(f => f.MediaAssetId);
            expectedKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mm in mediaList)
            {
                if (string.IsNullOrWhiteSpace(mm.Media.StorageKey))
                {
                    return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                        "DetectDiseases.InvalidStorageKey", $"Media asset {mm.MediaId} is missing storage key."));
                }

                if (frozenMap.TryGetValue(mm.MediaId, out var frozen) &&
                    !string.Equals(mm.Media.Checksum, frozen.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                        "DetectDiseases.MediaHashMismatch", $"Media asset {mm.MediaId} hash does not match frozen manifest hash."));
                }

                if (!expectedKeys.Add(mm.Media.StorageKey))
                {
                    return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                        "DetectDiseases.InvalidFrozenInputs", "Frozen COMBO inputs require unique storage keys."));
                }
            }

            if (mediaList.Count == 0)
            {
                return Result.Failure<PreparedDiseaseDetectionContext>(AppError.Conflict(
                    "DetectDiseases.InvalidFrozenInputs", "Frozen COMBO inputs require unique storage keys."));
            }
        }
        else
        {
            mediaList = await dataAccess.ListActiveMissionMediaAsync(missionId, frozenAssetIds: null, cancellationToken);
        }

        List<MetashapeTaskImageItem>? imageItems = null;
        if (mediaList.Count > 0)
        {
            imageItems = mediaList.Select(mm => new MetashapeTaskImageItem(
                !string.IsNullOrWhiteSpace(mm.Media.StorageKey)
                    ? mm.Media.StorageKey
                    : $"tenants/{tenantId}/media/{missionId}/{mm.MediaId:N}.jpg",
                mm.Media.Url)).ToList();
        }

        return Result.Success(new PreparedDiseaseDetectionContext(
            mission, captureMap, v3Context, mediaList, imageItems, expectedKeys));
    }

    public Task<DiseaseDetectionProgress?> GetProgressAsync(
        Guid missionId,
        CancellationToken cancellationToken) =>
        metashapeService.GetDiseaseProgressAsync(missionId, cancellationToken);

    public async Task<(bool Handled, string? Error)> ExecuteJobAsync(
        MissionImageJob job,
        Guid runId,
        CancellationToken cancellationToken)
    {
        MissionDiseaseInput input;
        try
        {
            input = job.ReadInput<MissionDiseaseInput>();
        }
        catch (Exception ex)
        {
            return (false, $"DetectDiseases.InvalidInput: {ex.Message}");
        }

        var contextResult = await PrepareContextAsync(job.TenantId, job.FarmId, job.MissionId, cancellationToken);
        if (contextResult.IsFailure)
        {
            return (false, FormatError(contextResult.Error));
        }

        var ctx = contextResult.Value;
        logger.LogInformation(
            "Executing background disease detection job {JobId} for Mission {MissionId} with {Count} images...",
            job.Id, job.MissionId, ctx.ImageItems?.Count ?? 0);

        var telemetryPoints = await dataAccess.ListMissionTelemetryPointsAsync(job.MissionId, cancellationToken);

        var startedAt = timeProvider.GetUtcNow();
        var preferTelemetryPosition = ctx.V3Context?.Policy.PreferTelemetryPosition
            ?? ComboInferencePolicyHelper.DefaultPreferTelemetryPosition;

        var result = await metashapeService.DetectMissionDiseasesAsync(
            job.MissionId,
            job.TenantId,
            ctx.ImageItems,
            ctx.V3Context?.Policy.Confidence ?? input.ConfidenceThreshold,
            ctx.V3Context is null ? input.PolygonGeoJson : null,
            telemetryPoints,
            preferTelemetryPosition,
            cancellationToken);

        if (!result.IsSuccess)
        {
            return (false, $"DetectDiseases.Failed: {result.ErrorMessage ?? "Failed to detect diseases."}");
        }

        if (ctx.ExpectedKeys is not null && !HasCompleteCoverage(result, ctx.ExpectedKeys))
        {
            return (false,
                "DetectDiseases.IncompleteImageCoverage: Every frozen COMBO input requires one successful outcome and every detection must reference a processed input.");
        }

        try
        {
            await SaveAndCompleteAsync(job, runId, input, ctx, result, startedAt, cancellationToken);
            return (true, null);
        }
        catch (DiseaseDetectionLocationException ex)
        {
            return (false, $"DetectDiseases.InvalidLocation: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            return (false, $"DetectDiseases.ProvenanceRequired: {ex.Message}");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Background disease detection job {JobId} failed while saving Mission {MissionId}", job.Id, job.MissionId);
            return (false, $"DetectDiseases.Failed: {ex.Message}");
        }
    }

    internal static bool HasCompleteCoverage(DetectMissionDiseasesResult result, HashSet<string> expectedKeys)
    {
        var outcomes = result.ImageOutcomes;
        var successfulKeys = new HashSet<string>(StringComparer.Ordinal);
        return outcomes is not null &&
            !outcomes.Any(outcome => outcome.Status != "SUCCESS" || !successfulKeys.Add(outcome.StorageKey)) &&
            successfulKeys.SetEquals(expectedKeys) &&
            result.Detections.All(detection =>
                detection.SourceStorageKey is { } key && successfulKeys.Contains(key));
    }

    private async Task<Result<V3ComboInferenceContext>> PrepareV3ComboContextAsync(
        Guid tenantId,
        Guid farmId,
        DroneMission mission,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var commercial = await dataAccess.GetCommercialSnapshotAsync(orderId, cancellationToken);

        if (commercial is null || commercial.ServiceCode != "COMBO" || !commercial.ScreensDisease)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.InvalidPurpose", "Only COMBO Capture missions with ScreensDisease enabled can run disease detection."));
        }

        var mapId = mission.InternallyApprovedMapVersionId ?? mission.SourceMapVersionId;
        if (mapId is null)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.CaptureMapRequired", "A referenced capture map is required."));
        }

        var captureMap = await dataAccess.GetV3CaptureMapAsync(
            tenantId, farmId, mission.FarmBoundaryVersionId, mapId.Value, cancellationToken);

        if (captureMap is null)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.CaptureMapRequired", "A valid internally approved or published capture map and boundary are required."));
        }

        var attemptRow = await dataAccess.GetProcessingCaptureAttemptAsync(
            tenantId, farmId, orderId, mission.CaptureAttemptId, cancellationToken);

        if (attemptRow is null || string.IsNullOrWhiteSpace(attemptRow.InputApprovalReference))
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.ApprovalRequired", "An approved capture input with valid approval reference is required."));
        }

        if (!Guid.TryParse(attemptRow.InputApprovalReference, out var approvalId))
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.ApprovalInvalid", "Capture attempt input approval reference is not a valid GUID."));
        }

        var preApproval = await dataAccess.GetCaptureInputApprovalAsync(
            approvalId, mission.CaptureAttemptId, cancellationToken);

        if (preApproval is null)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.ApprovalRequired", "Approved capture input record was not found for this attempt."));
        }

        var frozenFiles = await dataAccess.ListFrozenRawManifestFilesAsync(preApproval.ManifestId, cancellationToken);

        if (frozenFiles.Count == 0)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.FrozenFilesMissing", "No frozen raw images found in approved capture manifest."));
        }

        var approvedSnapshot = await dataAccess.GetVerifiedMappingSnapshotAsync(
            orderId, tenantId, farmId, mission.Id, attemptRow.Id,
            attemptRow.MappingSourceAttemptId, captureMap, cancellationToken);

        if (approvedSnapshot is null)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.PoleCountSnapshotRequired", "An approved pole count snapshot matching order, attempt, mission, base map and boundary is required."));
        }

        var mappingBatchRow = await dataAccess.GetMappingCandidateBatchAsync(
            tenantId, farmId, approvedSnapshot.MappingCandidateBatchId, cancellationToken);

        if (mappingBatchRow is null || mappingBatchRow.Status is not ("Approved" or "Applied"))
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.MappingBatchNotApproved", "Mapping candidate batch must be approved or applied for this snapshot."));
        }

        if (!Enum.TryParse<MappingKind>(mappingBatchRow.MappingKind, out var parsedMappingKind))
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.InvalidMappingKind", $"Mapping candidate batch has unrecognized MappingKind '{mappingBatchRow.MappingKind}'."));
        }

        var activeModels = await dataAccess.ListActiveDiseaseDetectionModelsAsync(cancellationToken);
        var policy = activeModels.Count == 1 ? ReadComboPolicy(activeModels[0]) : null;
        if (policy is null)
        {
            return Result.Failure<V3ComboInferenceContext>(AppError.Conflict(
                "DetectDiseases.ComboPolicyRequired",
                "COMBO requires one active disease detection model with a versioned comboInferencePolicy."));
        }

        return Result.Success(new V3ComboInferenceContext(
            OrderId: orderId,
            AttemptId: attemptRow.Id,
            MappingSourceAttemptId: attemptRow.MappingSourceAttemptId,
            Approval: preApproval,
            FrozenFiles: frozenFiles,
            SnapshotId: approvedSnapshot.Id,
            MappingBatchId: mappingBatchRow.Id,
            MappingKind: parsedMappingKind,
            CaptureMap: captureMap,
            Policy: policy));
    }

    private async Task SaveAndCompleteAsync(
        MissionImageJob trackingJob,
        Guid trackingRunId,
        MissionDiseaseInput input,
        PreparedDiseaseDetectionContext ctx,
        DetectMissionDiseasesResult result,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        if (result.Detections.Any(d => string.IsNullOrWhiteSpace(d.Id) || string.IsNullOrWhiteSpace(d.ClassName) ||
                !double.IsFinite(d.Lat) || !double.IsFinite(d.Lon) || d.Lat is < -90 or > 90 || d.Lon is < -180 or > 180 ||
                !double.IsFinite(d.Confidence) || d.Confidence is < 0 or > 1) ||
            result.Detections.Select(d => (d.ImageName, d.Id)).Distinct().Count() != result.Detections.Count)
        {
            throw new InvalidOperationException("Detection output needs unique source IDs, valid coordinates, classes and confidence.");
        }

        var v3Context = ctx.V3Context;
        var model = await dataAccess.FindDiseaseModelAsync(
                result.ModelName,
                v3Context?.Policy.ModelVersionId,
                cancellationToken)
            ?? throw new InvalidOperationException("Register the exact model name returned by the detector before publishing Plant Health output.");

        if (v3Context is not null && ReadComboPolicy(model) != v3Context.Policy)
        {
            throw new InvalidOperationException("The COMBO inference policy changed during processing.");
        }

        var metrics = model.Metrics.RootElement;
        string RequiredMetadata(string name) => metrics.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(field.GetString()) ? field.GetString()! :
            throw new InvalidOperationException($"The model registry is missing provenance metadata '{name}'.");

        var provenance = new PlantHealthProvenanceV4(
            RequiredMetadata("datasetId"),
            RequiredMetadata("datasetVersion"),
            RequiredMetadata("annotationRuleVersion"),
            model.Id,
            model.Version,
            "confidence:" + input.ConfidenceThreshold.ToString("R", CultureInfo.InvariantCulture),
            RequiredMetadata("boundaryPolicyVersion"));

        var sources = new DetectMissionDiseasesCommandHandler.DetectionSourceIndex(ctx.MediaList);
        var derivedObjects = await InspectDerivedImagesAsync(
            trackingJob.TenantId, trackingJob.MissionId, result, sources, cancellationToken);

        await dataAccess.ExecuteInSaveTransactionAsync(async (session, ct) =>
        {
            var completedAt = timeProvider.GetUtcNow();
            var missionObservedAt = ctx.Mission.EndedAt ?? ctx.Mission.StartedAt;

            if (v3Context is not null)
            {
                var orderRow = await session.LockOrderForUpdateAsync(v3Context.OrderId, ct);

                if (orderRow is null || !string.Equals(orderRow.Status, "Processing", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Survey order {v3Context.OrderId} is no longer in Processing status at commit time.");
                }

                var attemptRow = await session.LockAttemptForUpdateAsync(
                    trackingJob.TenantId, trackingJob.FarmId, v3Context.OrderId, v3Context.AttemptId, ct);

                if (attemptRow is null || !string.Equals(attemptRow.Status, "PROCESSING", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Capture attempt {v3Context.AttemptId} is no longer in PROCESSING status at commit time.");
                }

                if (!Guid.TryParse(attemptRow.InputApprovalReference, out var commitApprovalId) ||
                    commitApprovalId != v3Context.Approval.Id ||
                    !Guid.TryParse(attemptRow.ProcessingJobReference, out var commitJobRef) ||
                    commitJobRef != v3Context.Approval.ProcessingJobId ||
                    attemptRow.MappingSourceAttemptId != v3Context.MappingSourceAttemptId)
                {
                    throw new InvalidOperationException("Capture input approval, processing job or mapping source changed during inference.");
                }

                _ = await session.LockMissionForUpdateAsync(trackingJob.MissionId, ct);
                var version = await session.GetNextDiseaseJobAttemptNumberAsync(trackingJob.MissionId, ct);

                var approval = await session.GetCaptureInputApprovalAsync(
                    v3Context.Approval.Id, v3Context.AttemptId, ct)
                    ?? throw new InvalidOperationException("Approved capture input record not found at commit time.");

                if (approval.ManifestId != v3Context.Approval.ManifestId ||
                    approval.ManifestHash != v3Context.Approval.ManifestHash ||
                    approval.ProcessingJobId != v3Context.Approval.ProcessingJobId)
                {
                    throw new InvalidOperationException("Approved capture input record was altered at commit time.");
                }

                var recheckSnapshot = await session.GetVerifiedMappingSnapshotAsync(
                    v3Context.OrderId, trackingJob.TenantId, trackingJob.FarmId, trackingJob.MissionId,
                    v3Context.AttemptId, v3Context.MappingSourceAttemptId, v3Context.CaptureMap, ct)
                    ?? throw new InvalidOperationException("Approved pole count snapshot was missing or revoked at commit time.");

                if (recheckSnapshot.Id != v3Context.SnapshotId || recheckSnapshot.MappingCandidateBatchId != v3Context.MappingBatchId)
                {
                    throw new InvalidOperationException("Approved pole count snapshot or candidate batch changed during inference.");
                }

                var baselineMapId = orderRow.BaselineMapVersionId ?? v3Context.CaptureMap.BaseMapId;
                var policyVersionId = await session.GetCommercialPolicyVersionIdAsync(v3Context.OrderId, ct) ?? Guid.Empty;

                var comboProvenance = new ComboAnalysisProvenanceV1(
                    RequiredMetadata("datasetId"),
                    RequiredMetadata("datasetVersion"),
                    RequiredMetadata("annotationRuleVersion"),
                    model.Id,
                    model.Version,
                    v3Context.Policy.Version,
                    RequiredMetadata("boundaryPolicyVersion"));

                var derived = BuildDerivedImages(
                    trackingJob.TenantId, trackingJob.FarmId, trackingJob.MissionId, input.ActorId,
                    derivedObjects, completedAt);

                var matchingToleranceM = v3Context.Policy.MatchingToleranceMeters;

                var matched = await MatchDetectionsAsync(
                    session, trackingJob.FarmId, trackingJob.TenantId, trackingJob.MissionId, result.Detections, sources,
                    derived.MediaIds, matchingToleranceM, v3Context.Policy, v3Context, ct);

                var boundaryWkb = await session.GetFarmBoundaryEwkbAsync(
                    trackingJob.TenantId, trackingJob.FarmId, v3Context.CaptureMap.BoundaryId, ct);

                var farmBoundary = boundaryWkb is { Length: > 0 }
                    ? new WKBReader().Read(boundaryWkb)
                    : null;

                List<ProposedComboDiseaseZoneV1> proposedZones =
                    farmBoundary is { IsEmpty: false, IsValid: true }
                        ? BuildProposedDiseaseZones(
                            v3Context.OrderId, v3Context.AttemptId, version, v3Context.Policy, matched.ZoneFindings, farmBoundary)
                        : [];

                var comboSnapshot = new ComboAnalysisProcessingSnapshot(
                    SourceRevision: version,
                    CaptureAttemptId: v3Context.AttemptId,
                    FarmBoundaryVersionId: v3Context.CaptureMap.BoundaryId,
                    FarmBaseMapVersionId: v3Context.CaptureMap.BaseMapId,
                    BaselineMapVersionId: baselineMapId,
                    MappingCandidateBatchId: v3Context.MappingBatchId,
                    MappingKind: v3Context.MappingKind,
                    BusinessPolicyVersionId: policyVersionId,
                    InputApprovalId: approval.Id,
                    InputManifestId: approval.ManifestId,
                    InputManifestHash: approval.ManifestHash,
                    SupersedesHandoffId: null,
                    LimitationNotice: RequiredMetadata("teamLabelLimitation"),
                    Provenance: comboProvenance,
                    ApprovedJobReference: approval.ProcessingJobId,
                    DiseaseZones: proposedZones);

                var aiJob = AiProcessingJob.RecordCompletedComboRun(
                    trackingJob.MissionId,
                    model.Id,
                    comboSnapshot,
                    JsonSerializer.SerializeToDocument(new
                    {
                        InferencePolicy = v3Context.Policy,
                        captureMap = v3Context.CaptureMap,
                        MediaIds = ctx.MediaList.Select(m => m.MediaId).ToArray(),
                        mapping_candidate_batch_id = v3Context.MappingBatchId,
                        InputStorageKeys = ctx.MediaList.Select(m => m.Media.StorageKey).ToArray(),
                        image_outcomes = result.ImageOutcomes
                    }),
                    JsonSerializer.SerializeToDocument(result),
                    startedAt,
                    completedAt);

                var observations = BuildObservations(
                    trackingJob.FarmId, trackingJob.MissionId, aiJob.Id, model,
                    missionObservedAt, matched.Prepared);

                var detectedClassCodes = ExtractDetectedSuspectedClassCodes(result);
                var guides = await session.ListActiveDiseaseGuidesAsync(detectedClassCodes, completedAt, ct);

                var finalResult = result with { JobId = aiJob.Id, SourceRevision = version, Guides = guides };
                await session.SaveCompletedRunAsync(
                    aiJob,
                    derived.Assets,
                    derived.MissionMedia,
                    observations,
                    trackingJob.Id,
                    trackingRunId,
                    JsonSerializer.Serialize(finalResult),
                    completedAt,
                    ct);

                if (observations.Count > 0)
                {
                    logger.LogInformation(
                        "Successfully saved {Count} disease observations and {ZoneCount} proposed zones for Mission {MissionId} ({Infected} plants infected).",
                        observations.Count, proposedZones.Count, trackingJob.MissionId, matched.InfectedPlantCount);
                }
            }
            else
            {
                _ = await session.LockMissionForUpdateAsync(trackingJob.MissionId, ct);
                var version = await session.GetNextDiseaseJobAttemptNumberAsync(trackingJob.MissionId, ct);

                var snapshot = new PlantHealthProcessingSnapshot(
                    version, ctx.CaptureMap.BoundaryId, ctx.CaptureMap.BaseMapId,
                    provenance, RequiredMetadata("teamLabelLimitation"));

                var aiJob = AiProcessingJob.RecordCompletedHealthRun(
                    trackingJob.MissionId,
                    model.Id,
                    snapshot,
                    JsonSerializer.SerializeToDocument(new
                    {
                        input.ConfidenceThreshold,
                        captureMap = ctx.CaptureMap,
                        MediaIds = ctx.MediaList.Select(m => m.MediaId).ToArray()
                    }),
                    JsonSerializer.SerializeToDocument(result),
                    startedAt,
                    completedAt);

                var derived = BuildDerivedImages(
                    trackingJob.TenantId, trackingJob.FarmId, trackingJob.MissionId, input.ActorId,
                    derivedObjects, completedAt);

                var matchingToleranceM = input.MatchingToleranceMeters is > 0
                    ? input.MatchingToleranceMeters.Value
                    : ComboInferencePolicyHelper.DefaultMatchingToleranceMeters;

                var legacyPolicy = ComboInferencePolicyHelper.Read(model) is { } activePolicy
                    ? activePolicy with { MatchingToleranceMeters = matchingToleranceM }
                    : new ComboInferencePolicy(
                        model.Id,
                        model.Version,
                        input.ConfidenceThreshold,
                        ClusterRadiusMeters: 15.0,
                        BufferMeters: 3.0,
                        DefaultMinClusterTrees,
                        MatchingToleranceMeters: matchingToleranceM);

                var matched = await MatchDetectionsAsync(
                    session, trackingJob.FarmId, trackingJob.TenantId, trackingJob.MissionId, result.Detections, sources,
                    derived.MediaIds, matchingToleranceM, legacyPolicy, v3Context: null, ct);

                var observations = BuildObservations(
                    trackingJob.FarmId, trackingJob.MissionId, aiJob.Id, model,
                    missionObservedAt, matched.Prepared);

                var detectedClassCodes = ExtractDetectedSuspectedClassCodes(result);
                var guides = await session.ListActiveDiseaseGuidesAsync(detectedClassCodes, completedAt, ct);

                var finalResult = result with { JobId = aiJob.Id, SourceRevision = version, Guides = guides };
                await session.SaveCompletedRunAsync(
                    aiJob,
                    derived.Assets,
                    derived.MissionMedia,
                    observations,
                    trackingJob.Id,
                    trackingRunId,
                    JsonSerializer.Serialize(finalResult),
                    completedAt,
                    ct);

                if (observations.Count > 0)
                {
                    logger.LogInformation(
                        "Successfully saved {Count} disease observations to database for Mission {MissionId} ({Infected} plants infected).",
                        observations.Count, trackingJob.MissionId, matched.InfectedPlantCount);
                }
            }
        }, cancellationToken);
    }

    private static (Dictionary<string, Guid> MediaIds, List<MediaAsset> Assets, List<MissionMedia> MissionMedia) BuildDerivedImages(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid actorId,
        Dictionary<string, DetectMissionDiseasesCommandHandler.DerivedImage> derivedObjects,
        DateTimeOffset registeredAt)
    {
        var derivedMediaIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var assets = new List<MediaAsset>(derivedObjects.Count);
        var missionMedia = new List<MissionMedia>(derivedObjects.Count);
        foreach (var (key, info) in derivedObjects)
        {
            var asset = MediaAsset.Create(
                Guid.NewGuid(), tenantId, farmId, info.Source.Media.Provider,
                key, info.StorageUri, MediaType.Image, "image/jpeg",
                info.SizeBytes, info.Sha256, actorId, registeredAt);
            assets.Add(asset);
            missionMedia.Add(MissionMedia.Create(
                missionId, asset.Id, MissionMediaRole.Other, registeredAt, info.Source.CapturedAt));
            derivedMediaIds[key] = asset.Id;
        }
        return (derivedMediaIds, assets, missionMedia);
    }

    private sealed record PreparedDetection(
        DiseaseDetectionItem Detection,
        Guid FindingId,
        Guid? MatchedPlantId,
        Guid? PlantProfileId,
        Guid? MappingCandidateId,
        Guid? MappingCandidateRecordId,
        string? PlantCode,
        int? Row,
        int? Col,
        double? DistanceM,
        decimal? MatchConf,
        MissionMedia? Source,
        Guid? AnnotatedMediaId,
        Guid? CropMediaId,
        DirectionalPoleMatcher.DirectionalMatchMetadata DirectionalMetadata);

    internal sealed record ZoneFindingCandidate(
        Guid FindingId,
        string ClassName,
        double Lat,
        double Lon,
        decimal Confidence,
        Guid? PlantProfileId,
        Guid? MappingCandidateId,
        Guid? EvidenceMediaId);

    internal static PoleMatchOutcome MatchDetectionToPoles(
        double detectionLat,
        double detectionLon,
        IReadOnlyList<PlantMatchTarget> poles,
        double matchingToleranceM)
    {
        PlantMatchTarget? nearestPlant = null;
        var minDistance = double.MaxValue;

        foreach (var plant in poles)
        {
            var dist = CalculateHaversineMeters(detectionLat, detectionLon, plant.Latitude, plant.Longitude);
            if (dist < minDistance)
            {
                minDistance = dist;
                nearestPlant = plant;
            }
        }

        if (nearestPlant is null)
        {
            return new PoleMatchOutcome(false, null, null, null, null, null, null, null, null, null);
        }

        if (minDistance > matchingToleranceM)
        {
            // Keep measured GPS distance for review, but never attach a pole identity outside tolerance.
            return new PoleMatchOutcome(false, null, null, null, null, null, null, null, minDistance, null);
        }

        var matchConf = (decimal)Math.Round(Math.Max(0.1, 1.0 - (minDistance / matchingToleranceM)), 4);
        return new PoleMatchOutcome(
            IsWithinThreshold: true,
            MatchedPlantId: nearestPlant.PlantId,
            PlantProfileId: nearestPlant.PlantProfileId,
            MappingCandidateId: nearestPlant.SourceCandidateId ?? nearestPlant.MappingCandidateId,
            MappingCandidateRecordId: nearestPlant.MappingCandidateId,
            PlantCode: nearestPlant.PlantCode,
            Row: nearestPlant.RowIndex,
            Col: nearestPlant.ColumnIndex,
            DistanceM: minDistance,
            MatchConf: matchConf);
    }

    private static bool IsSuspectedDiseaseLabel(string? label) =>
        !string.IsNullOrWhiteSpace(label) &&
        (label.StartsWith("Disease", StringComparison.OrdinalIgnoreCase) ||
         !label.StartsWith("Healthy", StringComparison.OrdinalIgnoreCase));

    private static string[] ExtractDetectedSuspectedClassCodes(DetectMissionDiseasesResult result)
    {
        var rawLabels = result.DiseaseSummary
            .Where(kv => kv.Value > 0)
            .Select(kv => kv.Key)
            .Concat(result.Detections.Select(d => d.ClassName));

        return rawLabels
            .Where(IsSuspectedDiseaseLabel)
            .Select(ComboAnalysisV1Values.NormalizeSuspectedClassCode)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();
    }

    private static Task<List<PlantMatchTarget>> LoadMatchTargetsAsync(
        IMissionDiseaseJobSaveSession session,
        Guid farmId,
        Guid tenantId,
        V3ComboInferenceContext? v3Context,
        CancellationToken cancellationToken) =>
        v3Context is not null
            ? session.LoadV3MatchTargetsAsync(tenantId, farmId, v3Context.SnapshotId, v3Context.MappingBatchId, cancellationToken)
            : session.LoadFarmPlantMatchTargetsAsync(farmId, cancellationToken);

    private static async Task<(
        List<PreparedDetection> Prepared,
        List<ZoneFindingCandidate> ZoneFindings,
        int InfectedPlantCount)> MatchDetectionsAsync(
        IMissionDiseaseJobSaveSession session,
        Guid farmId,
        Guid tenantId,
        Guid missionId,
        IReadOnlyList<DiseaseDetectionItem> detections,
        DetectMissionDiseasesCommandHandler.DetectionSourceIndex sources,
        Dictionary<string, Guid> derivedMediaIds,
        double matchingToleranceM,
        ComboInferencePolicy policy,
        V3ComboInferenceContext? v3Context,
        CancellationToken cancellationToken)
    {
        var farmPlants = await LoadMatchTargetsAsync(session, farmId, tenantId, v3Context, cancellationToken);
        var effectivePolicy = policy with { MatchingToleranceMeters = matchingToleranceM };
        var telemetry = effectivePolicy.EnableDirectionalMatching
            ? await session.ListMissionTelemetryHeadingPointsAsync(missionId, cancellationToken)
            : [];
        var flightLegs = effectivePolicy.EnableDirectionalMatching
            ? DirectionalPoleMatcher.BuildFlightLegs(telemetry, effectivePolicy.TurnAngleThresholdDeg)
            : [];

        var rawCaptureTimes = new DateTimeOffset?[detections.Count];
        for (var i = 0; i < detections.Count; i++)
        {
            var src = sources.Find(detections[i]);
            // Ưu tiên thời gian đã hiệu chỉnh TelemetryTimeOffsetMs tường minh; nếu không có thì ưu tiên
            // EXIF GPSTimeStamp UTC từ detector (chung hệ giờ vệ tinh với Blackbox) rồi mới fallback CapturedAt của media.
            rawCaptureTimes[i] = (src?.CapturedAt is { } mediaCapturedAt && src.TelemetryTimeOffsetMs.HasValue)
                ? mediaCapturedAt.AddMilliseconds(src.TelemetryTimeOffsetMs.Value)
                : detections[i].CapturedAt ?? src?.CapturedAt;
        }

        var tzOffset = effectivePolicy.EnableDirectionalMatching
            ? DirectionalPoleMatcher.EstimateBatchTimezoneOffset(rawCaptureTimes, flightLegs)
            : TimeSpan.Zero;

        Guid? DerivedId(string? key) => key is not null && derivedMediaIds.TryGetValue(key, out var id) ? id : null;

        var zoneFindings = new List<ZoneFindingCandidate>();
        var prepared = new List<PreparedDetection>();
        var infectedKeys = new HashSet<Guid>();

        for (var i = 0; i < detections.Count; i++)
        {
            var detection = detections[i];
            var isDisease = IsSuspectedDiseaseLabel(detection.ClassName);
            var source = sources.Find(detection);
            DateTimeOffset? captureTimeUtc = rawCaptureTimes[i] is { } rawTime
                ? rawTime - tzOffset
                : null;

            var directionalResult = DirectionalPoleMatcher.MatchDetection(
                detection.Lat,
                detection.Lon,
                captureTimeUtc,
                farmPlants,
                telemetry,
                flightLegs,
                effectivePolicy);

            var match = directionalResult.Outcome;

            if (match.IsWithinThreshold && isDisease && (match.PlantProfileId ?? match.MatchedPlantId) is Guid infectedKey)
            {
                infectedKeys.Add(infectedKey);
            }

            var annotatedMediaId = DerivedId(detection.AnnotatedStorageKey);
            var cropMediaId = DerivedId(detection.CropStorageKey);
            var findingId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{missionId:D}/{detection.ImageName}/{detection.Id}")).AsSpan(0, 16));

            if (v3Context is not null &&
                match.IsWithinThreshold &&
                isDisease &&
                (match.PlantProfileId.HasValue || match.MappingCandidateId.HasValue) &&
                detection.Confidence >= v3Context.Policy.Confidence)
            {
                zoneFindings.Add(new ZoneFindingCandidate(
                    findingId,
                    detection.ClassName,
                    directionalResult.Metadata.CompensatedLat ?? detection.Lat,
                    directionalResult.Metadata.CompensatedLon ?? detection.Lon,
                    (decimal)detection.Confidence,
                    match.PlantProfileId,
                    match.MappingCandidateId,
                    source?.MediaId));
            }

            prepared.Add(new PreparedDetection(
                detection,
                findingId,
                match.MatchedPlantId,
                match.PlantProfileId,
                match.MappingCandidateId,
                match.MappingCandidateRecordId,
                match.PlantCode,
                match.Row,
                match.Col,
                match.DistanceM,
                match.MatchConf,
                source,
                annotatedMediaId,
                cropMediaId,
                directionalResult.Metadata));
        }

        return (prepared, zoneFindings, infectedKeys.Count);
    }

    private static List<MissionPlantObservation> BuildObservations(
        Guid farmId,
        Guid missionId,
        Guid aiJobId,
        AiModelVersion model,
        DateTimeOffset? missionObservedAt,
        List<PreparedDetection> prepared)
    {
        var observations = new List<MissionPlantObservation>(prepared.Count);
        foreach (var item in prepared)
        {
            var d = item.Detection;
            var metadataDoc = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                source_finding_id = item.FindingId,
                observed_at = item.Source?.CapturedAt ?? missionObservedAt
                    ?? throw new InvalidOperationException("Capture time or Mission flight time is required for observed-time provenance."),
                suggested_plant_id = item.MatchedPlantId,
                detection_id = d.Id,
                class_id = d.ClassId,
                class_name = d.ClassName,
                image_name = d.ImageName,
                crop_image_url = d.CropImageUrl,
                annotated_image_url = d.AnnotatedImageUrl,
                source_storage_key = item.Source?.Media.StorageKey,
                annotated_media_id = item.AnnotatedMediaId,
                crop_media_id = item.CropMediaId,
                bbox = new[] { d.BboxX, d.BboxY, d.BboxW, d.BboxH },
                plant_code = item.PlantCode,
                row = item.Row,
                col = item.Col,
                plant_profile_id = item.PlantProfileId,
                mapping_candidate_id = item.MappingCandidateId,
                mapping_candidate_record_id = item.MappingCandidateRecordId,
                directional_matching = item.DirectionalMetadata.DirectionalApplied,
                flight_leg_index = item.DirectionalMetadata.LegIndex,
                position_source = item.DirectionalMetadata.PositionSource,
                heading_deg = item.DirectionalMetadata.HeadingDeg,
                camera_look_deg = item.DirectionalMetadata.CameraLookDeg,
                camera_offset_m = item.DirectionalMetadata.OffsetMeters,
                compensated_lat = item.DirectionalMetadata.CompensatedLat,
                compensated_lon = item.DirectionalMetadata.CompensatedLon,
                along_track_m = item.DirectionalMetadata.AlongTrackMeters,
                cross_track_m = item.DirectionalMetadata.CrossTrackMeters,
                row_progress_time = item.DirectionalMetadata.RowProgressTime,
                row_progress_pole = item.DirectionalMetadata.RowProgressPole,
                telemetry_time_offset_s = item.DirectionalMetadata.TimeOffsetSeconds,
                match_skip_reason = item.DirectionalMetadata.SkipReason
            }));

            var obsLat = item.DirectionalMetadata.CompensatedLat ?? d.Lat;
            var obsLon = item.DirectionalMetadata.CompensatedLon ?? d.Lon;

            observations.Add(MissionPlantObservation.Create(
                farmId: farmId,
                missionId: missionId,
                detectedLocation: new Point(obsLon, obsLat) { SRID = 4326 },
                detectionConfidence: (decimal)Math.Clamp(d.Confidence, 0.0, 1.0),
                suggestedPlantId: item.MatchedPlantId,
                resolvedPlantId: null,
                gpsDistanceM: DetectMissionDiseasesCommandHandler.GetGpsDistanceMeters(item.DistanceM, d.ImageName),
                matchingParameters: metadataDoc,
                evidenceMediaId: item.Source?.MediaId,
                reviewStatus: ObservationReviewStatus.Pending,
                aiJobId: aiJobId,
                modelVersionId: model.Id,
                matchConfidence: item.MatchConf,
                selectedMatchStrategy: MatchStrategy.GpsOnly,
                matchingAlgorithmVersion: model.Version));
        }

        return observations;
    }

    private async Task<Dictionary<string, DetectMissionDiseasesCommandHandler.DerivedImage>> InspectDerivedImagesAsync(
        Guid tenantId,
        Guid missionId,
        DetectMissionDiseasesResult result,
        DetectMissionDiseasesCommandHandler.DetectionSourceIndex sources,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, DetectMissionDiseasesCommandHandler.DerivedImage>(StringComparer.Ordinal);
        var candidates = result.Detections
            .SelectMany(d => new[] { (Key: d.AnnotatedStorageKey, Sha: d.AnnotatedSha256, Detection: d), (Key: d.CropStorageKey, Sha: d.CropSha256, Detection: d) })
            .Where(c => c.Key is not null)
            .GroupBy(c => c.Key!, StringComparer.Ordinal)
            .Select(g => g.First());

        foreach (var (key, sha, detection) in candidates)
        {
            var source = sources.Find(detection);
            var uri = DetectMissionDiseasesCommandHandler.DerivedStorageUri(key!, sha, source, tenantId, missionId);
            var info = uri is null ? null : await objectStorage.GetInfoAsync(uri, cancellationToken);
            if (uri is null || info is not { FileSizeBytes: > 0 })
            {
                logger.LogWarning("Skipping disease evidence image {StorageKey} for Mission {MissionId}: invalid reference or object not found.", key, missionId);
                continue;
            }
            found[key!] = new DetectMissionDiseasesCommandHandler.DerivedImage(source!, uri, info.FileSizeBytes, sha!.ToLowerInvariant());
        }

        return found;
    }

    private static string FormatError(AppError error) => $"{error.Code}: {error.Description}";

    private static double CalculateHaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371000;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        return r * c;
    }

    private static Guid CreateVersion5(Guid namespaceId, string name)
    {
        var namespaceBytes = namespaceId.ToByteArray();
        SwapGuidByteOrder(namespaceBytes);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[namespaceBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(namespaceBytes, 0, input, 0, namespaceBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, input, namespaceBytes.Length, nameBytes.Length);

#pragma warning disable CA5350
        var hash = SHA1.HashData(input);
#pragma warning restore CA5350
        var guidBytes = hash[..16];
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        SwapGuidByteOrder(guidBytes);
        return new Guid(guidBytes);
    }

    private static void SwapGuidByteOrder(byte[] bytes)
    {
        (bytes[0], bytes[3]) = (bytes[3], bytes[0]);
        (bytes[1], bytes[2]) = (bytes[2], bytes[1]);
        (bytes[4], bytes[5]) = (bytes[5], bytes[4]);
    }

    internal const int DefaultMinClusterTrees = 3;

    private static ComboInferencePolicy? ReadComboPolicy(AiModelVersion model) =>
        ComboInferencePolicyHelper.Read(model);

    internal static List<ProposedComboDiseaseZoneV1> BuildProposedDiseaseZones(
        Guid orderId,
        Guid attemptId,
        int version,
        ComboInferencePolicy policy,
        List<ZoneFindingCandidate> items,
        Geometry? farmBoundary = null)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var wgs84Factory = new GeometryFactory(new PrecisionModel(), 4326);
        var eligibleItems = farmBoundary is null
            ? items
            : items.Where(item =>
                farmBoundary.Covers(wgs84Factory.CreatePoint(new Coordinate(item.Lon, item.Lat))))
                .ToList();

        if (eligibleItems.Count == 0)
        {
            return [];
        }

        var groups = eligibleItems.OrderBy(item => item.FindingId)
            .GroupBy(i => ComboAnalysisV1Values.NormalizeSuspectedClassCode(i.ClassName), StringComparer.Ordinal)
            .ToList();

        var zones = new List<ProposedComboDiseaseZoneV1>();
        int zoneIndex = 0;
        var minClusterTrees = Math.Max(1, policy.MinClusterTrees);

        foreach (var group in groups)
        {
            var classCode = group.Key;
            var groupItems = group.GroupBy(item => (item.PlantProfileId, item.MappingCandidateId))
                .Select(matches => matches.OrderByDescending(item => item.Confidence).First())
                .ToList();
            var n = groupItems.Count;
            var visited = new bool[n];
            var clusters = new List<List<ZoneFindingCandidate>>();

            for (int i = 0; i < n; i++)
            {
                if (visited[i]) continue;

                var currentCluster = new List<ZoneFindingCandidate>();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visited[i] = true;

                while (queue.Count > 0)
                {
                    var u = queue.Dequeue();
                    currentCluster.Add(groupItems[u]);

                    for (int v = 0; v < n; v++)
                    {
                        if (visited[v]) continue;

                        var dist = CalculateHaversineMeters(groupItems[u].Lat, groupItems[u].Lon, groupItems[v].Lat, groupItems[v].Lon);
                        if (dist <= policy.ClusterRadiusMeters)
                        {
                            visited[v] = true;
                            queue.Enqueue(v);
                        }
                    }
                }

                if (currentCluster.Count >= minClusterTrees)
                {
                    clusters.Add(currentCluster);
                }
            }

            foreach (var (polygon, members) in clusters.SelectMany(cluster =>
                BuildClusterPolygons(cluster, policy.BufferMeters, farmBoundary, wgs84Factory)))
            {
                zoneIndex++;
                var memberships = new List<ProposedDiseaseZoneMembershipV1>();
                var zoneMedia = new List<EvidenceMediaReferenceV4>();

                foreach (var item in members)
                {
                    memberships.Add(new ProposedDiseaseZoneMembershipV1(
                        FindingId: item.FindingId,
                        PlantProfileId: item.PlantProfileId,
                        MappingCandidateId: item.MappingCandidateId,
                        Confidence: item.Confidence));

                    if (item.EvidenceMediaId.HasValue && zoneMedia.All(m => m.MediaAssetId != item.EvidenceMediaId.Value))
                    {
                        zoneMedia.Add(new EvidenceMediaReferenceV4(item.EvidenceMediaId.Value, "source_image"));
                    }
                }

                var proposalId = CreateVersion5(
                    ComboAnalysisNamespace,
                    $"{orderId:D}:{attemptId:D}:{version}:{zoneIndex}").ToString("D");

                zones.Add(new ProposedComboDiseaseZoneV1(
                    SourceProposalId: proposalId,
                    Geometry: polygon,
                    SuspectedClassCode: classCode,
                    MembershipVersion: 1,
                    Memberships: memberships,
                    GuidanceCandidates: [],
                    EvidenceMedia: zoneMedia));
            }
        }

        return zones;
    }

    private static IEnumerable<(GeoJsonPolygonV3 Geometry, List<ZoneFindingCandidate> Members)> BuildClusterPolygons(
        List<ZoneFindingCandidate> cluster,
        double bufferMeters,
        Geometry? farmBoundary,
        GeometryFactory wgs84Factory)
    {
        const double metersPerLatitudeDegree = 111_195.0;
        const int bufferQuadrantSegments = 6;

        var refLat = cluster.Average(i => i.Lat);
        var refLon = cluster.Average(i => i.Lon);
        var metersPerLon = metersPerLatitudeDegree * Math.Max(1e-6, Math.Cos(refLat * Math.PI / 180.0));

        var metricFactory = new GeometryFactory();
        var metricCoords = cluster
            .Select(i => new Coordinate(
                (i.Lon - refLon) * metersPerLon,
                (i.Lat - refLat) * metersPerLatitudeDegree))
            .Distinct()
            .ToArray();

        Geometry metricHull = metricCoords.Length == 1
            ? metricFactory.CreatePoint(metricCoords[0])
            : metricFactory.CreateMultiPointFromCoords(metricCoords).ConvexHull();

        var bufferedMetric = metricHull.Buffer(bufferMeters, bufferQuadrantSegments) as Polygon
            ?? throw new InvalidOperationException("Failed to build buffered convex hull polygon for disease cluster.");

        var shell = ProjectRingToWgs84(bufferedMetric.ExteriorRing.Coordinates, refLon, refLat, metersPerLon, metersPerLatitudeDegree, wgs84Factory);
        var rawPolygon = wgs84Factory.CreatePolygon(shell);
        if (!rawPolygon.IsValid && rawPolygon.Buffer(0) is Polygon repaired && !repaired.IsEmpty)
        {
            rawPolygon = repaired;
        }

        if (rawPolygon.IsEmpty || !rawPolygon.IsValid)
        {
            yield break;
        }

        var clusterPoints = cluster.Select(finding => (
            Finding: finding,
            Point: wgs84Factory.CreatePoint(new Coordinate(finding.Lon, finding.Lat))))
            .ToArray();

        var assignedFindingIds = new HashSet<Guid>();
        var polygons = ClipClusterPolygon(rawPolygon, farmBoundary)
            .OrderBy(polygon => polygon.EnvelopeInternal.MinX)
            .ThenBy(polygon => polygon.EnvelopeInternal.MinY);

        foreach (var polygon in polygons)
        {
            if (polygon.ExteriorRing.NumPoints is < 4 or > 10_000 ||
                polygon.InteriorRings.Length >= 128 ||
                polygon.InteriorRings.Any(ring => ring.NumPoints is < 4 or > 10_000))
            {
                continue;
            }

            // A finding at a shared boundary point belongs to the first eligible polygon only.
            var members = clusterPoints
                .Where(item => !assignedFindingIds.Contains(item.Finding.FindingId) && polygon.Covers(item.Point))
                .Select(item => item.Finding)
                .ToList();
            if (members.Count == 0)
            {
                continue;
            }

            var rings = new List<IReadOnlyList<IReadOnlyList<double>>>
            {
                ToGeoJsonRing(polygon.ExteriorRing.Coordinates)
            };
            foreach (var hole in polygon.InteriorRings)
            {
                rings.Add(ToGeoJsonRing(hole.Coordinates));
            }

            assignedFindingIds.UnionWith(members.Select(member => member.FindingId));
            yield return (new GeoJsonPolygonV3("Polygon", rings), members);
        }
    }

    internal static IEnumerable<Polygon> ClipClusterPolygon(Polygon rawPolygon, Geometry? farmBoundary)
    {
        if (farmBoundary is null || farmBoundary.Covers(rawPolygon))
        {
            return [rawPolygon];
        }

        var clipped = RobustIntersection(rawPolygon, farmBoundary);
        var polygons = EnumerateZonePolygons(clipped).ToList();
        if (polygons.All(farmBoundary.Covers))
        {
            return polygons;
        }

        // Redo the overlay from the original polygon so rounded vertices from the first cut are discarded.
        const double boundaryInsetDegrees = 1e-9;
        var interiorBoundary = farmBoundary.Buffer(-boundaryInsetDegrees);
        var corrected = RobustIntersection(rawPolygon, interiorBoundary);
        return EnumerateZonePolygons(corrected).Where(farmBoundary.Covers);
    }

    // The classic overlay throws TopologyException ("found non-noded intersection") when farm boundaries carry
    // near-coincident vertices; OverlayNGRobust falls back to snapping/snap-rounding instead of failing the job.
    private static Geometry RobustIntersection(Geometry a, Geometry b) =>
        OverlayNGRobust.Overlay(a, b, SpatialFunction.Intersection);

    private static LinearRing ProjectRingToWgs84(
        Coordinate[] metricCoords,
        double refLon,
        double refLat,
        double metersPerLon,
        double metersPerLat,
        GeometryFactory factory)
    {
        var coords = new Coordinate[metricCoords.Length];
        for (int i = 0; i < metricCoords.Length; i++)
        {
            var lon = Math.Clamp(refLon + metricCoords[i].X / metersPerLon, -180.0, 180.0);
            var lat = Math.Clamp(refLat + metricCoords[i].Y / metersPerLat, -90.0, 90.0);
            coords[i] = new Coordinate(lon, lat);
        }

        if (coords.Length > 0 && !coords[0].Equals2D(coords[^1]))
        {
            coords[^1] = new Coordinate(coords[0].X, coords[0].Y);
        }

        return factory.CreateLinearRing(coords);
    }

    private static IEnumerable<Polygon> EnumerateZonePolygons(Geometry geometry)
    {
        if (geometry is Polygon { IsEmpty: false, IsValid: true } polygon)
        {
            yield return polygon;
        }
        else if (geometry is GeometryCollection collection)
        {
            for (int i = 0; i < collection.NumGeometries; i++)
            {
                foreach (var part in EnumerateZonePolygons(collection.GetGeometryN(i)))
                {
                    yield return part;
                }
            }
        }
    }

    private static List<IReadOnlyList<double>> ToGeoJsonRing(Coordinate[] ringCoords)
    {
        var ring = new List<IReadOnlyList<double>>(ringCoords.Length);
        foreach (var coord in ringCoords)
        {
            ring.Add([coord.X, coord.Y]);
        }

        if (ring.Count > 0 && (ring[0][0] != ring[^1][0] || ring[0][1] != ring[^1][1]))
        {
            ring.Add([ring[0][0], ring[0][1]]);
        }

        return ring;
    }
}
