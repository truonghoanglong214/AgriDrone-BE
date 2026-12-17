using System.ComponentModel.DataAnnotations;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Api.Contracts.Surveys.V3;

public sealed record PublishFieldCheckinPolicyApiRequest(
    bool RequireForStartFlight,
    [param: Range(60, 1800)] int ChallengeTtlSeconds,
    [param: Range(0, 1800)] int ChallengeReuseMinRemainingSeconds,
    bool EnforceCapturedAfterChallenge,
    [param: Range(30, 1800)] int MaxCaptureAgeSeconds,
    [param: Range(0, 300)] int MaxFutureSkewSeconds,
    [param: Range(5.0, 1000.0)] double MaxGpsAccuracyMeters,
    [param: Range(10.0, 5000.0)] double FarmBufferMeters,
    [param: Required] FieldCheckinOutOfRangeMode? OutOfRangeMode,
    [param: Range(1, 20)] int MaxEvidencesPerStagePerAttempt,
    [param: Range(524_288, 10_485_760)] int MaxFileSizeBytes,
    [param: Range(0, int.MaxValue)] int? ExpectedLatestVersion,
    [param: Required, StringLength(100, MinimumLength = 1)] string ReasonCode,
    [param: StringLength(500)] string? EvidenceReference = null);

public sealed class SubmitCaptureFieldCheckinFormRequest
{
    public IFormFile? File { get; set; }
    public string? Nonce { get; set; }
    public Guid? OperationId { get; set; }
    public string? Sha256 { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? HorizontalAccuracyMeters { get; set; }
    public bool? IsMockLocationDetected { get; set; }
    public DateTimeOffset? DeviceCapturedAt { get; set; }
    public string? ClientPlatform { get; set; }
    public string? DeviceModel { get; set; }
    public string? Stage { get; set; }
    public string? Note { get; set; }
}
