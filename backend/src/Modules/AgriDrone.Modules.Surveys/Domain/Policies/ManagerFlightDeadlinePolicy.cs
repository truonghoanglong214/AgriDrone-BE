using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class ManagerFlightDeadlinePolicy : Entity
{
    private ManagerFlightDeadlinePolicy() { }

    public int VersionNumber { get; private set; }
    public Guid? PredecessorVersionId { get; private set; }
    public int DefaultDeadlineDays { get; private set; }
    public int MinAllowedDeadlineDays { get; private set; }
    public int MaxAllowedDeadlineDays { get; private set; }
    public bool AllowPerOrderOverride { get; private set; }
    public string TimeZoneId { get; private set; } = null!;
    public DateTimeOffset EffectiveFrom { get; private set; }
    public DateTimeOffset? EffectiveTo { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string ReasonCode { get; private set; } = null!;
    public string? EvidenceReference { get; private set; }

    public static ManagerFlightDeadlinePolicy Create(
        Guid id,
        int versionNumber,
        Guid? predecessorVersionId,
        int defaultDeadlineDays,
        int minAllowedDeadlineDays,
        int maxAllowedDeadlineDays,
        bool allowPerOrderOverride,
        string timeZoneId,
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

        if (minAllowedDeadlineDays is < 1 or > 90)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minAllowedDeadlineDays),
                minAllowedDeadlineDays,
                "Minimum allowed deadline days must be between 1 and 90.");
        }

        if (maxAllowedDeadlineDays is < 1 or > 180 || maxAllowedDeadlineDays < minAllowedDeadlineDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxAllowedDeadlineDays),
                maxAllowedDeadlineDays,
                "Maximum allowed deadline days must be between MinAllowedDeadlineDays and 180.");
        }

        if (defaultDeadlineDays is < 1 or > 90 ||
            defaultDeadlineDays < minAllowedDeadlineDays ||
            defaultDeadlineDays > maxAllowedDeadlineDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(defaultDeadlineDays),
                defaultDeadlineDays,
                "Default deadline days must be between 1 and 90 and fall within [MinAllowedDeadlineDays, MaxAllowedDeadlineDays].");
        }

        var normalizedTimeZone = PolicyValidationGuard.NormalizeRequired(timeZoneId, 100, nameof(timeZoneId));
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(normalizedTimeZone);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ArgumentException(
                $"TimeZone '{normalizedTimeZone}' is not recognized.",
                nameof(timeZoneId),
                ex);
        }

        var normalizedReasonCode = PolicyValidationGuard.NormalizeRequired(reasonCode, 100, nameof(reasonCode));
        var normalizedEvidence = PolicyValidationGuard.NormalizeOptional(evidenceReference, 500, nameof(evidenceReference));

        return new ManagerFlightDeadlinePolicy
        {
            Id = id,
            VersionNumber = versionNumber,
            PredecessorVersionId = predecessorVersionId,
            DefaultDeadlineDays = defaultDeadlineDays,
            MinAllowedDeadlineDays = minAllowedDeadlineDays,
            MaxAllowedDeadlineDays = maxAllowedDeadlineDays,
            AllowPerOrderOverride = allowPerOrderOverride,
            TimeZoneId = normalizedTimeZone,
            EffectiveFrom = effectiveFrom,
            EffectiveTo = effectiveTo,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            ReasonCode = normalizedReasonCode,
            EvidenceReference = normalizedEvidence
        };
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

    public int ResolveDays(int? requestedDays)
    {
        if (!requestedDays.HasValue)
        {
            return DefaultDeadlineDays;
        }

        var days = requestedDays.Value;
        if (!AllowPerOrderOverride && days != DefaultDeadlineDays)
        {
            throw new SurveyDomainException(
                "MANAGER_FLIGHT_DEADLINE_OVERRIDE_NOT_ALLOWED",
                "The active manager flight deadline policy does not allow overriding the default deadline days per order.");
        }

        if (days < MinAllowedDeadlineDays || days > MaxAllowedDeadlineDays)
        {
            throw new SurveyDomainException(
                "MANAGER_FLIGHT_DEADLINE_DAYS_OUT_OF_RANGE",
                $"Requested flight deadline days ({days}) must fall within [{MinAllowedDeadlineDays}, {MaxAllowedDeadlineDays}].");
        }

        return days;
    }
}
