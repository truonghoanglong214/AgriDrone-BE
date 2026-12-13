using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Orders;

public interface ICaptureFieldCheckinCoordinator
{
    Task<Result<FieldCheckinChallengeView>> IssueChallengeAsync(
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken = default);

    Task<Result<CaptureFieldEvidenceView>> SubmitFieldCheckinAsync(
        SubmitFieldCheckinInput input,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetAttemptEvidencesAsync(
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetOrderEvidencesAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);

    Task<Result<Uri>> GetEvidenceDownloadUriAsync(
        Guid orderId,
        Guid? attemptId,
        Guid evidenceId,
        CancellationToken cancellationToken = default);
}

public sealed record SubmitFieldCheckinInput(
    Guid OrderId,
    Guid AttemptId,
    Stream FileStream,
    string Nonce,
    Guid OperationId,
    string Sha256,
    double Latitude,
    double Longitude,
    double HorizontalAccuracyMeters,
    bool IsMockLocationDetected,
    DateTimeOffset DeviceCapturedAt,
    string ClientPlatform,
    string? DeviceModel,
    string? Stage,
    string? Note);

public sealed record FieldCheckinChallengeView(
    Guid ChallengeId,
    Guid PolicyVersionId,
    int PolicyVersionNumber,
    string Nonce,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    bool EnforceCapturedAfterChallenge,
    int MaxCaptureAgeSeconds,
    int MaxFutureSkewSeconds,
    double AllowedRadiusMeters,
    string DistanceReferenceSource,
    double MaxGpsAccuracyMeters,
    int MaxFileSizeBytes,
    int MaxEvidencesPerStagePerAttempt,
    int ExistingEvidenceCount,
    bool Reused);

public sealed record CaptureFieldEvidenceView(
    Guid EvidenceId,
    Guid PolicyVersionId,
    Guid SurveyOrderId,
    Guid CaptureAttemptId,
    CaptureFieldEvidenceStage Stage,
    CaptureFieldEvidenceVerificationStatus VerificationStatus,
    string? VerificationNote,
    double Latitude,
    double Longitude,
    double HorizontalAccuracyMeters,
    double DistanceToFarmMeters,
    double AllowedRadiusMeters,
    string DistanceReferenceSource,
    bool IsMockLocationDetected,
    DateTimeOffset DeviceCapturedAt,
    DateTimeOffset ServerReceivedAt,
    string ClientPlatform,
    string? DeviceModel,
    string Sha256,
    string ContentType,
    long FileSizeBytes,
    string? Note,
    bool IsReplay);
