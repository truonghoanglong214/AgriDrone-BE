using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class CaptureFieldCheckinChallenge : Entity
{
    private CaptureFieldCheckinChallenge() { }

    public Guid PolicyVersionId { get; private set; }
    public Guid SurveyOrderId { get; private set; }
    public Guid CaptureAttemptId { get; private set; }
    public Guid SystemManagerProfileId { get; private set; }
    public string Nonce { get; private set; } = null!;
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? ConsumedAt { get; private set; }
    public Guid? ConsumedEvidenceId { get; private set; }

    public static CaptureFieldCheckinChallenge Create(
        Guid id,
        Guid policyVersionId,
        Guid surveyOrderId,
        Guid captureAttemptId,
        Guid systemManagerProfileId,
        string nonce,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
    {
        DomainGuard.NotEmpty(id, nameof(id));
        DomainGuard.NotEmpty(policyVersionId, nameof(policyVersionId));
        DomainGuard.NotEmpty(surveyOrderId, nameof(surveyOrderId));
        DomainGuard.NotEmpty(captureAttemptId, nameof(captureAttemptId));
        DomainGuard.NotEmpty(systemManagerProfileId, nameof(systemManagerProfileId));
        DomainGuard.Utc(issuedAt, nameof(issuedAt));
        DomainGuard.Utc(expiresAt, nameof(expiresAt));

        if (expiresAt <= issuedAt)
        {
            throw new ArgumentOutOfRangeException(
                nameof(expiresAt),
                expiresAt,
                "ExpiresAt must be strictly greater than IssuedAt.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(nonce, nameof(nonce));
        var normalizedNonce = nonce.Trim();
        if (normalizedNonce.Length is < 32 or > 64)
        {
            throw new ArgumentException(
                "Challenge nonce must be between 32 and 64 characters.",
                nameof(nonce));
        }

        return new CaptureFieldCheckinChallenge
        {
            Id = id,
            PolicyVersionId = policyVersionId,
            SurveyOrderId = surveyOrderId,
            CaptureAttemptId = captureAttemptId,
            SystemManagerProfileId = systemManagerProfileId,
            Nonce = normalizedNonce,
            IssuedAt = issuedAt,
            ExpiresAt = expiresAt
        };
    }

    public bool CanReuse(DateTimeOffset nowUtc, int minRemainingSeconds)
    {
        DomainGuard.Utc(nowUtc, nameof(nowUtc));

        return ConsumedAt is null &&
               minRemainingSeconds > 0 &&
               (ExpiresAt - nowUtc).TotalSeconds > minRemainingSeconds;
    }

    public bool IsValidFor(
        Guid surveyOrderId,
        Guid captureAttemptId,
        Guid systemManagerProfileId,
        DateTimeOffset nowUtc)
    {
        DomainGuard.Utc(nowUtc, nameof(nowUtc));

        return SurveyOrderId == surveyOrderId &&
               CaptureAttemptId == captureAttemptId &&
               SystemManagerProfileId == systemManagerProfileId &&
               ConsumedAt is null &&
               nowUtc <= ExpiresAt;
    }

    public void Consume(Guid evidenceId, DateTimeOffset consumedAt)
    {
        DomainGuard.NotEmpty(evidenceId, nameof(evidenceId));
        DomainGuard.Utc(consumedAt, nameof(consumedAt));

        if (ConsumedAt.HasValue || consumedAt > ExpiresAt)
        {
            throw new SurveyDomainException(
                "FIELD_CHECKIN_CHALLENGE_INVALID",
                "Phiên chụp ảnh đã hết hạn hoặc đã sử dụng; cần mở phiên mới để chụp lại.");
        }

        ConsumedAt = consumedAt;
        ConsumedEvidenceId = evidenceId;
    }
}
