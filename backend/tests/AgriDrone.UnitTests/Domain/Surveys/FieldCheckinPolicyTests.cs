using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Domain.Surveys;

public sealed class FieldCheckinPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 3, 0, 0, TimeSpan.Zero);

    private static FieldCheckinPolicy CreateValidPolicy(
        Guid? id = null,
        int versionNumber = 1,
        Guid? predecessorVersionId = null,
        bool requireForStartFlight = true,
        int challengeTtlSeconds = 300,
        int challengeReuseMinRemainingSeconds = 60,
        bool enforceCapturedAfterChallenge = true,
        int maxCaptureAgeSeconds = 300,
        int maxFutureSkewSeconds = 60,
        double maxGpsAccuracyMeters = 150,
        double farmBufferMeters = 300,
        FieldCheckinOutOfRangeMode outOfRangeMode = FieldCheckinOutOfRangeMode.StrictReject,
        int maxEvidencesPerStagePerAttempt = 3,
        int maxFileSizeBytes = 5_242_880) =>
        FieldCheckinPolicy.Create(
            id ?? Guid.NewGuid(),
            versionNumber,
            predecessorVersionId,
            requireForStartFlight,
            challengeTtlSeconds,
            challengeReuseMinRemainingSeconds,
            enforceCapturedAfterChallenge,
            maxCaptureAgeSeconds,
            maxFutureSkewSeconds,
            maxGpsAccuracyMeters,
            farmBufferMeters,
            outOfRangeMode,
            maxEvidencesPerStagePerAttempt,
            maxFileSizeBytes,
            T0,
            null,
            Guid.NewGuid(),
            T0,
            "INITIAL_FIELD_CHECKIN_POLICY");

    [Fact]
    public void PolicyRejectsOutOfBoundsConfigurationValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(challengeTtlSeconds: 59));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(challengeTtlSeconds: 1801));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(challengeTtlSeconds: 300, challengeReuseMinRemainingSeconds: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(challengeTtlSeconds: 300, challengeReuseMinRemainingSeconds: 301));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxCaptureAgeSeconds: 29));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxCaptureAgeSeconds: 1801));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxFutureSkewSeconds: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxFutureSkewSeconds: 301));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxGpsAccuracyMeters: 4.9));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxGpsAccuracyMeters: 1000.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(farmBufferMeters: 9.9));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(farmBufferMeters: 5000.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxEvidencesPerStagePerAttempt: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxEvidencesPerStagePerAttempt: 21));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxFileSizeBytes: 524_287));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateValidPolicy(maxFileSizeBytes: 10_485_761));

        var policy = CreateValidPolicy();
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.Close(T0));
        policy.Close(T0.AddMinutes(5));
        Assert.Equal(T0.AddMinutes(5), policy.EffectiveTo);
    }

    [Fact]
    public void PolicyEnforceCapturedAfterChallengeToggleControlsPreChallengePhotos()
    {
        var strictPolicy = CreateValidPolicy(
            enforceCapturedAfterChallenge: true,
            maxCaptureAgeSeconds: 300,
            maxFutureSkewSeconds: 60);

        var issuedAt = T0;
        Assert.True(strictPolicy.IsCapturedBeforeChallenge(issuedAt.AddSeconds(-61), issuedAt));
        Assert.False(strictPolicy.IsCapturedBeforeChallenge(issuedAt.AddSeconds(-60), issuedAt));
        Assert.False(strictPolicy.IsCapturedBeforeChallenge(issuedAt.AddSeconds(10), issuedAt));

        var relaxedPolicy = CreateValidPolicy(
            versionNumber: 2,
            predecessorVersionId: strictPolicy.Id,
            enforceCapturedAfterChallenge: false,
            maxCaptureAgeSeconds: 300,
            maxFutureSkewSeconds: 60);

        Assert.False(relaxedPolicy.IsCapturedBeforeChallenge(issuedAt.AddSeconds(-120), issuedAt));
        Assert.False(relaxedPolicy.IsTimeSkewInvalid(issuedAt.AddSeconds(-120), issuedAt));
        Assert.True(relaxedPolicy.IsTimeSkewInvalid(issuedAt.AddSeconds(-301), issuedAt));
        Assert.True(relaxedPolicy.IsTimeSkewInvalid(issuedAt.AddSeconds(61), issuedAt));
    }

    [Fact]
    public void ChallengeCanReuseAndPreventsDoubleConsumeOrExpiredConsume()
    {
        var orderId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        var managerProfileId = Guid.NewGuid();
        var nonce = new string('a', 64);

        var challenge = CaptureFieldCheckinChallenge.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            orderId,
            attemptId,
            managerProfileId,
            nonce,
            T0,
            T0.AddSeconds(300));

        Assert.True(challenge.CanReuse(T0.AddSeconds(239), 60));
        Assert.False(challenge.CanReuse(T0.AddSeconds(240), 60));
        Assert.False(challenge.CanReuse(T0, 0));

        Assert.True(challenge.IsValidFor(orderId, attemptId, managerProfileId, T0.AddSeconds(10)));
        Assert.False(challenge.IsValidFor(Guid.NewGuid(), attemptId, managerProfileId, T0.AddSeconds(10)));
        Assert.False(challenge.IsValidFor(orderId, attemptId, managerProfileId, T0.AddSeconds(301)));

        var evidenceId = Guid.NewGuid();
        challenge.Consume(evidenceId, T0.AddSeconds(30));

        Assert.Equal(evidenceId, challenge.ConsumedEvidenceId);
        Assert.False(challenge.CanReuse(T0.AddSeconds(31), 60));
        Assert.False(challenge.IsValidFor(orderId, attemptId, managerProfileId, T0.AddSeconds(31)));
        Assert.Throws<SurveyDomainException>(() => challenge.Consume(Guid.NewGuid(), T0.AddSeconds(32)));

        var expiredChallenge = CaptureFieldCheckinChallenge.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            orderId,
            attemptId,
            managerProfileId,
            new string('b', 64),
            T0,
            T0.AddSeconds(60));
        Assert.Throws<SurveyDomainException>(() => expiredChallenge.Consume(Guid.NewGuid(), T0.AddSeconds(61)));
    }

    [Fact]
    public void EvidenceCreateNormalizesCoordinatesCreatesSrid4326PointAndRequiresChallengeForPreFlight()
    {
        var validSha256Upper = new string('A', 64);
        var challengeId = Guid.NewGuid();

        var evidence = CaptureFieldEvidence.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            CaptureFieldEvidenceStage.PreFlightCheckin,
            challengeId,
            "minio://agridrone/capture-field-evidence/t/o/a/photo.jpg",
            "IMAGE/JPEG",
            1_024_000,
            validSha256Upper,
            10.923456,
            108.123456,
            8.5,
            42.3,
            300.0,
            "approved_boundary",
            false,
            T0.AddSeconds(10),
            null,
            T0.AddSeconds(12),
            "android",
            "Samsung SM-S918B",
            "Check-in at gate",
            CaptureFieldEvidenceVerificationStatus.Verified,
            null,
            Guid.NewGuid(),
            Guid.NewGuid(),
            T0.AddSeconds(12));

        Assert.Equal(new string('a', 64), evidence.Sha256);
        Assert.Equal("ANDROID", evidence.ClientPlatform);
        Assert.Equal("image/jpeg", evidence.ContentType);
        Assert.Equal("APPROVED_BOUNDARY", evidence.DistanceReferenceSource);
        Assert.Equal(4326, evidence.Location.SRID);
        Assert.Equal(108.123456, evidence.Location.X);
        Assert.Equal(10.923456, evidence.Location.Y);

        Assert.Throws<ArgumentException>(() => CaptureFieldEvidence.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            CaptureFieldEvidenceStage.PreFlightCheckin,
            null,
            "minio://agridrone/capture-field-evidence/t/o/a/photo.jpg",
            "image/jpeg",
            1024,
            validSha256Upper,
            10.0,
            108.0,
            5.0,
            10.0,
            300.0,
            "APPROVED_BOUNDARY",
            false,
            T0,
            null,
            T0,
            "IOS",
            null,
            null,
            CaptureFieldEvidenceVerificationStatus.Verified,
            null,
            Guid.NewGuid(),
            Guid.NewGuid(),
            T0));

        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureFieldEvidence.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            CaptureFieldEvidenceStage.PreFlightCheckin,
            challengeId,
            "minio://agridrone/capture-field-evidence/t/o/a/photo.jpg",
            "image/jpeg",
            1024,
            validSha256Upper,
            91.0,
            108.0,
            5.0,
            10.0,
            300.0,
            "APPROVED_BOUNDARY",
            false,
            T0,
            null,
            T0,
            "IOS",
            null,
            null,
            CaptureFieldEvidenceVerificationStatus.Verified,
            null,
            Guid.NewGuid(),
            Guid.NewGuid(),
            T0));
    }
}
