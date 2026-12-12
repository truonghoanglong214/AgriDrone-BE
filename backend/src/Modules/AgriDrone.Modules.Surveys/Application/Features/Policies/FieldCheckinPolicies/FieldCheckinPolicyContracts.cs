using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.FieldCheckinPolicies;

public sealed record PublishFieldCheckinPolicyCommand(
    bool RequireForStartFlight,
    int ChallengeTtlSeconds,
    int ChallengeReuseMinRemainingSeconds,
    bool EnforceCapturedAfterChallenge,
    int MaxCaptureAgeSeconds,
    int MaxFutureSkewSeconds,
    double MaxGpsAccuracyMeters,
    double FarmBufferMeters,
    FieldCheckinOutOfRangeMode OutOfRangeMode,
    int MaxEvidencesPerStagePerAttempt,
    int MaxFileSizeBytes,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference = null)
    : IRequest<Result<PublishFieldCheckinPolicyResponse>>;

public sealed record PublishFieldCheckinPolicyResponse(
    Guid PolicyId,
    int VersionNumber,
    Guid? PredecessorVersionId,
    bool RequireForStartFlight,
    int ChallengeTtlSeconds,
    int ChallengeReuseMinRemainingSeconds,
    bool EnforceCapturedAfterChallenge,
    int MaxCaptureAgeSeconds,
    int MaxFutureSkewSeconds,
    double MaxGpsAccuracyMeters,
    double FarmBufferMeters,
    FieldCheckinOutOfRangeMode OutOfRangeMode,
    int MaxEvidencesPerStagePerAttempt,
    int MaxFileSizeBytes,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    string ReasonCode,
    string? EvidenceReference);

public sealed record GetFieldCheckinPoliciesQuery(int Offset, int Limit)
    : IRequest<FieldCheckinPolicyItem[]>;

public sealed record GetActiveFieldCheckinPolicyQuery()
    : IRequest<Result<FieldCheckinPolicyItem>>;

public sealed record FieldCheckinPolicyItem(
    Guid Id,
    int VersionNumber,
    Guid? PredecessorVersionId,
    bool RequireForStartFlight,
    int ChallengeTtlSeconds,
    int ChallengeReuseMinRemainingSeconds,
    bool EnforceCapturedAfterChallenge,
    int MaxCaptureAgeSeconds,
    int MaxFutureSkewSeconds,
    double MaxGpsAccuracyMeters,
    double FarmBufferMeters,
    FieldCheckinOutOfRangeMode OutOfRangeMode,
    int MaxEvidencesPerStagePerAttempt,
    int MaxFileSizeBytes,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string ReasonCode,
    string? EvidenceReference);
