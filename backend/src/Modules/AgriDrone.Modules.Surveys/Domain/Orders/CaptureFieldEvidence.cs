using AgriDrone.SharedKernel.Domain;
using NetTopologySuite.Geometries;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class CaptureFieldEvidence : Entity
{
    public const int PhysicalMaxFileSizeBytes = 10_485_760;

    private static readonly HashSet<string> AllowedPlatforms = new(StringComparer.Ordinal)
    {
        "ANDROID",
        "IOS"
    };

    private static readonly HashSet<string> AllowedDistanceSources = new(StringComparer.Ordinal)
    {
        "APPROVED_BOUNDARY",
        "FARM_POLYGON",
        "FARM_CENTER_AREA"
    };

    private CaptureFieldEvidence() { }

    public Guid PolicyVersionId { get; private set; }
    public Guid SurveyOrderId { get; private set; }
    public Guid CaptureAttemptId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid FarmId { get; private set; }
    public Guid SystemManagerProfileId { get; private set; }
    public CaptureFieldEvidenceStage Stage { get; private set; }
    public Guid? ChallengeId { get; private set; }
    public string MinioObjectKey { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long FileSizeBytes { get; private set; }
    public string Sha256 { get; private set; } = null!;
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public Point Location { get; private set; } = null!;
    public double HorizontalAccuracyMeters { get; private set; }
    public double DistanceToFarmMeters { get; private set; }
    public double AllowedRadiusMeters { get; private set; }
    public string DistanceReferenceSource { get; private set; } = null!;
    public bool IsMockLocationDetected { get; private set; }
    public DateTimeOffset DeviceCapturedAt { get; private set; }
    public DateTimeOffset? ExifCapturedAt { get; private set; }
    public DateTimeOffset ServerReceivedAt { get; private set; }
    public string ClientPlatform { get; private set; } = null!;
    public string? DeviceModel { get; private set; }
    public string? Note { get; private set; }
    public CaptureFieldEvidenceVerificationStatus VerificationStatus { get; private set; }
    public string? VerificationNote { get; private set; }
    public Guid OperationId { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static CaptureFieldEvidence Create(
        Guid id,
        Guid policyVersionId,
        Guid surveyOrderId,
        Guid captureAttemptId,
        Guid tenantId,
        Guid farmId,
        Guid systemManagerProfileId,
        CaptureFieldEvidenceStage stage,
        Guid? challengeId,
        string minioObjectKey,
        string contentType,
        long fileSizeBytes,
        string sha256,
        double latitude,
        double longitude,
        double horizontalAccuracyMeters,
        double distanceToFarmMeters,
        double allowedRadiusMeters,
        string distanceReferenceSource,
        bool isMockLocationDetected,
        DateTimeOffset deviceCapturedAt,
        DateTimeOffset? exifCapturedAt,
        DateTimeOffset serverReceivedAt,
        string clientPlatform,
        string? deviceModel,
        string? note,
        CaptureFieldEvidenceVerificationStatus verificationStatus,
        string? verificationNote,
        Guid operationId,
        Guid submittedBy,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(id, nameof(id));
        DomainGuard.NotEmpty(policyVersionId, nameof(policyVersionId));
        DomainGuard.NotEmpty(surveyOrderId, nameof(surveyOrderId));
        DomainGuard.NotEmpty(captureAttemptId, nameof(captureAttemptId));
        DomainGuard.NotEmpty(tenantId, nameof(tenantId));
        DomainGuard.NotEmpty(farmId, nameof(farmId));
        DomainGuard.NotEmpty(systemManagerProfileId, nameof(systemManagerProfileId));
        DomainGuard.NotEmpty(operationId, nameof(operationId));
        DomainGuard.NotEmpty(submittedBy, nameof(submittedBy));

        DomainGuard.Utc(deviceCapturedAt, nameof(deviceCapturedAt));
        if (exifCapturedAt.HasValue)
        {
            DomainGuard.Utc(exifCapturedAt.Value, nameof(exifCapturedAt));
        }

        DomainGuard.Utc(serverReceivedAt, nameof(serverReceivedAt));
        DomainGuard.Utc(createdAt, nameof(createdAt));

        if (!Enum.IsDefined(stage))
        {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "Field evidence stage is invalid.");
        }

        if (!Enum.IsDefined(verificationStatus))
        {
            throw new ArgumentOutOfRangeException(
                nameof(verificationStatus),
                verificationStatus,
                "Verification status is invalid.");
        }

        if (stage == CaptureFieldEvidenceStage.PreFlightCheckin &&
            (!challengeId.HasValue || challengeId.Value == Guid.Empty))
        {
            throw new ArgumentException(
                "ChallengeId is required for PRE_FLIGHT_CHECKIN evidence.",
                nameof(challengeId));
        }

        if (challengeId.HasValue && challengeId.Value == Guid.Empty)
        {
            throw new ArgumentException("ChallengeId cannot be empty.", nameof(challengeId));
        }

        if (double.IsNaN(latitude) || double.IsInfinity(latitude) || latitude is < -90.0 or > 90.0)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "Latitude must be between -90 and 90.");
        }

        if (double.IsNaN(longitude) || double.IsInfinity(longitude) || longitude is < -180.0 or > 180.0)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "Longitude must be between -180 and 180.");
        }

        if (double.IsNaN(horizontalAccuracyMeters) ||
            double.IsInfinity(horizontalAccuracyMeters) ||
            horizontalAccuracyMeters < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizontalAccuracyMeters),
                horizontalAccuracyMeters,
                "Horizontal accuracy meters must be non-negative.");
        }

        if (double.IsNaN(distanceToFarmMeters) ||
            double.IsInfinity(distanceToFarmMeters) ||
            distanceToFarmMeters < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(distanceToFarmMeters),
                distanceToFarmMeters,
                "Distance to farm meters must be non-negative.");
        }

        if (double.IsNaN(allowedRadiusMeters) ||
            double.IsInfinity(allowedRadiusMeters) ||
            allowedRadiusMeters <= 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(allowedRadiusMeters),
                allowedRadiusMeters,
                "Allowed radius meters must be positive.");
        }

        if (fileSizeBytes is <= 0 or > PhysicalMaxFileSizeBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fileSizeBytes),
                fileSizeBytes,
                $"File size bytes must be between 1 and {PhysicalMaxFileSizeBytes}.");
        }

        var normalizedObjectKey = PolicyValidationGuard.NormalizeRequired(minioObjectKey, 500, nameof(minioObjectKey));
        var normalizedContentType = PolicyValidationGuard.NormalizeRequired(contentType, 50, nameof(contentType)).ToLowerInvariant();
        if (normalizedContentType is not ("image/jpeg" or "image/png"))
        {
            throw new ArgumentException("ContentType must be image/jpeg or image/png.", nameof(contentType));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sha256, nameof(sha256));
        var normalizedSha256 = sha256.Trim().ToLowerInvariant();
        if (!IsLowerHex64(normalizedSha256))
        {
            throw new ArgumentException("SHA-256 must be a 64-character hexadecimal string.", nameof(sha256));
        }

        var normalizedDistanceSource = PolicyValidationGuard.NormalizeRequired(
            distanceReferenceSource,
            32,
            nameof(distanceReferenceSource)).ToUpperInvariant();
        if (!AllowedDistanceSources.Contains(normalizedDistanceSource))
        {
            throw new ArgumentException(
                $"Unsupported distance reference source '{distanceReferenceSource}'.",
                nameof(distanceReferenceSource));
        }

        var normalizedPlatform = PolicyValidationGuard.NormalizeRequired(
            clientPlatform,
            20,
            nameof(clientPlatform)).ToUpperInvariant();
        if (!AllowedPlatforms.Contains(normalizedPlatform))
        {
            throw new ArgumentException(
                "ClientPlatform must be ANDROID or IOS.",
                nameof(clientPlatform));
        }

        var normalizedDeviceModel = PolicyValidationGuard.NormalizeOptional(deviceModel, 120, nameof(deviceModel));
        var normalizedNote = PolicyValidationGuard.NormalizeOptional(note, 500, nameof(note));
        var normalizedVerificationNote = PolicyValidationGuard.NormalizeOptional(
            verificationNote,
            500,
            nameof(verificationNote));

        return new CaptureFieldEvidence
        {
            Id = id,
            PolicyVersionId = policyVersionId,
            SurveyOrderId = surveyOrderId,
            CaptureAttemptId = captureAttemptId,
            TenantId = tenantId,
            FarmId = farmId,
            SystemManagerProfileId = systemManagerProfileId,
            Stage = stage,
            ChallengeId = challengeId,
            MinioObjectKey = normalizedObjectKey,
            ContentType = normalizedContentType,
            FileSizeBytes = fileSizeBytes,
            Sha256 = normalizedSha256,
            Latitude = latitude,
            Longitude = longitude,
            Location = new Point(longitude, latitude) { SRID = 4326 },
            HorizontalAccuracyMeters = horizontalAccuracyMeters,
            DistanceToFarmMeters = distanceToFarmMeters,
            AllowedRadiusMeters = allowedRadiusMeters,
            DistanceReferenceSource = normalizedDistanceSource,
            IsMockLocationDetected = isMockLocationDetected,
            DeviceCapturedAt = deviceCapturedAt,
            ExifCapturedAt = exifCapturedAt,
            ServerReceivedAt = serverReceivedAt,
            ClientPlatform = normalizedPlatform,
            DeviceModel = normalizedDeviceModel,
            Note = normalizedNote,
            VerificationStatus = verificationStatus,
            VerificationNote = normalizedVerificationNote,
            OperationId = operationId,
            SubmittedBy = submittedBy,
            CreatedAt = createdAt
        };
    }

    private static bool IsLowerHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }
}
