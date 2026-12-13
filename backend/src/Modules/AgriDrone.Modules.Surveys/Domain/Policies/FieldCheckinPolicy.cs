using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class FieldCheckinPolicy : Entity
{
    private FieldCheckinPolicy() { }

    public int VersionNumber { get; private set; }
    public Guid? PredecessorVersionId { get; private set; }
    public bool RequireForStartFlight { get; private set; }
    public int ChallengeTtlSeconds { get; private set; }
    public int ChallengeReuseMinRemainingSeconds { get; private set; }
    public bool EnforceCapturedAfterChallenge { get; private set; }
    public int MaxCaptureAgeSeconds { get; private set; }
    public int MaxFutureSkewSeconds { get; private set; }
    public double MaxGpsAccuracyMeters { get; private set; }
    public double FarmBufferMeters { get; private set; }
    public FieldCheckinOutOfRangeMode OutOfRangeMode { get; private set; }
    public int MaxEvidencesPerStagePerAttempt { get; private set; }
    public int MaxFileSizeBytes { get; private set; }
    public DateTimeOffset EffectiveFrom { get; private set; }
    public DateTimeOffset? EffectiveTo { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string ReasonCode { get; private set; } = null!;
    public string? EvidenceReference { get; private set; }

    public static FieldCheckinPolicy Create(
        Guid id,
        int versionNumber,
        Guid? predecessorVersionId,
        bool requireForStartFlight,
        int challengeTtlSeconds,
        int challengeReuseMinRemainingSeconds,
        bool enforceCapturedAfterChallenge,
        int maxCaptureAgeSeconds,
        int maxFutureSkewSeconds,
        double maxGpsAccuracyMeters,
        double farmBufferMeters,
        FieldCheckinOutOfRangeMode outOfRangeMode,
        int maxEvidencesPerStagePerAttempt,
        int maxFileSizeBytes,
        DateTimeOffset effectiveFrom,
        DateTimeOffset? effectiveTo,
        Guid createdBy,
        DateTimeOffset createdAt,
        string reasonCode,
        string? evidenceReference = null)
    {
        DomainGuard.NotEmpty(id, nameof(id));
        DomainGuard.NotEmpty(createdBy, nameof(createdBy));
        DomainGuard.Utc(createdAt, nameof(createdAt));

        PolicyValidationGuard.ValidateVersionAndPredecessor(id, versionNumber, predecessorVersionId);
        PolicyValidationGuard.ValidateEffectiveWindow(effectiveFrom, effectiveTo);

        if (challengeTtlSeconds is < 60 or > 1800)
        {
            throw new ArgumentOutOfRangeException(
                nameof(challengeTtlSeconds),
                challengeTtlSeconds,
                "Challenge TTL seconds must be between 60 and 1800.");
        }

        if (challengeReuseMinRemainingSeconds < 0 || challengeReuseMinRemainingSeconds > challengeTtlSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(challengeReuseMinRemainingSeconds),
                challengeReuseMinRemainingSeconds,
                "Challenge reuse minimum remaining seconds must be between 0 and ChallengeTtlSeconds.");
        }

        if (maxCaptureAgeSeconds is < 30 or > 1800)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxCaptureAgeSeconds),
                maxCaptureAgeSeconds,
                "Max capture age seconds must be between 30 and 1800.");
        }

        if (maxFutureSkewSeconds is < 0 or > 300)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxFutureSkewSeconds),
                maxFutureSkewSeconds,
                "Max future skew seconds must be between 0 and 300.");
        }

        if (double.IsNaN(maxGpsAccuracyMeters) ||
            double.IsInfinity(maxGpsAccuracyMeters) ||
            maxGpsAccuracyMeters is < 5.0 or > 1000.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxGpsAccuracyMeters),
                maxGpsAccuracyMeters,
                "Max GPS accuracy meters must be between 5 and 1000.");
        }

        if (double.IsNaN(farmBufferMeters) ||
            double.IsInfinity(farmBufferMeters) ||
            farmBufferMeters is < 10.0 or > 5000.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(farmBufferMeters),
                farmBufferMeters,
                "Farm buffer meters must be between 10 and 5000.");
        }

        if (!Enum.IsDefined(outOfRangeMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(outOfRangeMode),
                outOfRangeMode,
                "Out-of-range mode is invalid.");
        }

        if (maxEvidencesPerStagePerAttempt is < 1 or > 20)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxEvidencesPerStagePerAttempt),
                maxEvidencesPerStagePerAttempt,
                "Max evidences per stage per attempt must be between 1 and 20.");
        }

        if (maxFileSizeBytes is < 524_288 or > 10_485_760)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxFileSizeBytes),
                maxFileSizeBytes,
                "Max file size bytes must be between 524288 and 10485760.");
        }

        var normalizedReasonCode = PolicyValidationGuard.NormalizeRequired(reasonCode, 100, nameof(reasonCode));
        var normalizedEvidence = PolicyValidationGuard.NormalizeOptional(evidenceReference, 500, nameof(evidenceReference));

        return new FieldCheckinPolicy
        {
            Id = id,
            VersionNumber = versionNumber,
            PredecessorVersionId = predecessorVersionId,
            RequireForStartFlight = requireForStartFlight,
            ChallengeTtlSeconds = challengeTtlSeconds,
            ChallengeReuseMinRemainingSeconds = challengeReuseMinRemainingSeconds,
            EnforceCapturedAfterChallenge = enforceCapturedAfterChallenge,
            MaxCaptureAgeSeconds = maxCaptureAgeSeconds,
            MaxFutureSkewSeconds = maxFutureSkewSeconds,
            MaxGpsAccuracyMeters = maxGpsAccuracyMeters,
            FarmBufferMeters = farmBufferMeters,
            OutOfRangeMode = outOfRangeMode,
            MaxEvidencesPerStagePerAttempt = maxEvidencesPerStagePerAttempt,
            MaxFileSizeBytes = maxFileSizeBytes,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            ReasonCode = normalizedReasonCode,
            EvidenceReference = normalizedEvidence
        };
    }

    public bool IsTimeSkewInvalid(DateTimeOffset deviceCapturedAtUtc, DateTimeOffset serverNowUtc)
    {
        DomainGuard.Utc(deviceCapturedAtUtc, nameof(deviceCapturedAtUtc));
        DomainGuard.Utc(serverNowUtc, nameof(serverNowUtc));

        return deviceCapturedAtUtc > serverNowUtc.AddSeconds(MaxFutureSkewSeconds) ||
               serverNowUtc - deviceCapturedAtUtc > TimeSpan.FromSeconds(MaxCaptureAgeSeconds);
    }

    public bool IsCapturedBeforeChallenge(DateTimeOffset deviceCapturedAtUtc, DateTimeOffset challengeIssuedAtUtc)
    {
        DomainGuard.Utc(deviceCapturedAtUtc, nameof(deviceCapturedAtUtc));
        DomainGuard.Utc(challengeIssuedAtUtc, nameof(challengeIssuedAtUtc));

        return EnforceCapturedAfterChallenge &&
               deviceCapturedAtUtc < challengeIssuedAtUtc.AddSeconds(-MaxFutureSkewSeconds);
    }

    public void Close(DateTimeOffset effectiveTo)
    {
        DomainGuard.Utc(effectiveTo, nameof(effectiveTo));
        if (effectiveTo <= EffectiveFrom)
        {
            throw new ArgumentOutOfRangeException(
                nameof(effectiveTo),
                effectiveTo,
                "EffectiveTo must be strictly greater than EffectiveFrom.");
        }

        EffectiveTo = effectiveTo;
    }
}
