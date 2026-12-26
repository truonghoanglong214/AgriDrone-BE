using AgriDrone.Modules.Missions.Application.Features.Processing;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Domain.Processing;

namespace AgriDrone.Modules.Missions.Application.Abstractions.Processing;

internal sealed record TelemetryHeadingPoint(
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double? HeadingDeg,
    double? SpeedMps);

internal sealed record ComboCommercialSnapshotRow(
    string ServiceCode,
    bool ScreensDisease,
    Guid BusinessPolicyVersionId);

internal sealed record ComboAttemptRow(
    Guid Id,
    string? InputApprovalReference,
    Guid? MappingSourceAttemptId);

internal sealed record ComboSnapshotRow(
    Guid Id,
    Guid MappingCandidateBatchId);

internal sealed record ComboMappingBatchRow(
    Guid Id,
    string MappingKind,
    string Status);

internal sealed record ComboOrderLockRow(
    Guid Id,
    string Status,
    Guid? BaselineMapVersionId);

internal sealed record ComboAttemptLockRow(
    Guid Id,
    string Status,
    string? InputApprovalReference,
    string? ProcessingJobReference,
    Guid? MappingSourceAttemptId);

internal interface IMissionDiseaseJobDataAccess
{
    Task<ComboCommercialSnapshotRow?> GetCommercialSnapshotAsync(
        Guid orderId,
        CancellationToken cancellationToken);

    Task<CaptureMapRef?> GetV3CaptureMapAsync(
        Guid tenantId,
        Guid farmId,
        Guid? boundaryId,
        Guid mapId,
        CancellationToken cancellationToken);

    Task<CaptureMapRef?> GetPlantHealthCaptureMapAsync(
        Guid tenantId,
        Guid farmId,
        Guid? boundaryId,
        Guid? sourceMapVersionId,
        CancellationToken cancellationToken);

    Task<ComboAttemptRow?> GetProcessingCaptureAttemptAsync(
        Guid tenantId,
        Guid farmId,
        Guid orderId,
        Guid? attemptId,
        CancellationToken cancellationToken);

    Task<ComboApprovalRow?> GetCaptureInputApprovalAsync(
        Guid approvalId,
        Guid? attemptId,
        CancellationToken cancellationToken);

    Task<List<FrozenManifestFileRow>> ListFrozenRawManifestFilesAsync(
        Guid manifestId,
        CancellationToken cancellationToken);

    Task<ComboSnapshotRow?> GetVerifiedMappingSnapshotAsync(
        Guid orderId,
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid attemptId,
        Guid? mappingSourceAttemptId,
        CaptureMapRef map,
        CancellationToken cancellationToken);

    Task<ComboMappingBatchRow?> GetMappingCandidateBatchAsync(
        Guid tenantId,
        Guid farmId,
        Guid batchId,
        CancellationToken cancellationToken);

    Task<List<AiModelVersion>> ListActiveDiseaseDetectionModelsAsync(
        CancellationToken cancellationToken);

    Task<List<MissionMedia>> ListActiveMissionMediaAsync(
        Guid missionId,
        IReadOnlyCollection<Guid>? frozenAssetIds,
        CancellationToken cancellationToken);

    Task<List<MissionTelemetryPointItem>> ListMissionTelemetryPointsAsync(
        Guid missionId,
        CancellationToken cancellationToken);

    Task<AiModelVersion?> FindDiseaseModelAsync(
        string modelName,
        Guid? modelVersionId,
        CancellationToken cancellationToken);

    Task ExecuteInSaveTransactionAsync(
        Func<IMissionDiseaseJobSaveSession, CancellationToken, Task> action,
        CancellationToken cancellationToken);
}

internal interface IMissionDiseaseJobSaveSession
{
    Task<ComboOrderLockRow?> LockOrderForUpdateAsync(
        Guid orderId,
        CancellationToken cancellationToken);

    Task<ComboAttemptLockRow?> LockAttemptForUpdateAsync(
        Guid tenantId,
        Guid farmId,
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken);

    Task<DroneMission> LockMissionForUpdateAsync(
        Guid missionId,
        CancellationToken cancellationToken);

    Task<int> GetNextDiseaseJobAttemptNumberAsync(
        Guid missionId,
        CancellationToken cancellationToken);

    Task<ComboApprovalRow?> GetCaptureInputApprovalAsync(
        Guid approvalId,
        Guid attemptId,
        CancellationToken cancellationToken);

    Task<ComboSnapshotRow?> GetVerifiedMappingSnapshotAsync(
        Guid orderId,
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid attemptId,
        Guid? mappingSourceAttemptId,
        CaptureMapRef map,
        CancellationToken cancellationToken);

    Task<Guid?> GetCommercialPolicyVersionIdAsync(
        Guid orderId,
        CancellationToken cancellationToken);

    Task<byte[]?> GetFarmBoundaryEwkbAsync(
        Guid tenantId,
        Guid farmId,
        Guid boundaryId,
        CancellationToken cancellationToken);

    Task<List<MissionDiseaseJobProcessor.PlantMatchTarget>> LoadV3MatchTargetsAsync(
        Guid tenantId,
        Guid farmId,
        Guid snapshotId,
        Guid mappingBatchId,
        CancellationToken cancellationToken);

    Task<List<MissionDiseaseJobProcessor.PlantMatchTarget>> LoadFarmPlantMatchTargetsAsync(
        Guid farmId,
        CancellationToken cancellationToken);

    Task<List<TelemetryHeadingPoint>> ListMissionTelemetryHeadingPointsAsync(
        Guid missionId,
        CancellationToken cancellationToken);

    Task<List<DiseaseGuideItem>> ListActiveDiseaseGuidesAsync(
        IReadOnlyCollection<string> suspectedClassCodes,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken);

    Task SaveCompletedRunAsync(
        AiProcessingJob aiJob,
        IReadOnlyCollection<MediaAsset> derivedAssets,
        IReadOnlyCollection<MissionMedia> derivedMissionMedia,
        IReadOnlyCollection<MissionPlantObservation> observations,
        Guid trackingJobId,
        Guid trackingRunId,
        string outputJson,
        DateTimeOffset completedAt,
        CancellationToken cancellationToken);
}
