using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class SurveyRequestQuoteSnapshot : Entity
{
    private SurveyRequestQuoteSnapshot() { }

    public Guid SurveyRequestId { get; private set; }
    public Guid BusinessPolicyVersionId { get; private set; }
    public string PolicyFingerprint { get; private set; } = null!;
    public Guid SurveyServiceRevisionId { get; private set; }
    public int SurveyServiceRevisionVersion { get; private set; }
    public Guid PriceVersionId { get; private set; }
    public int PriceVersionNumber { get; private set; }
    public decimal PricePerPole { get; private set; }
    public string Currency { get; private set; } = null!;
    public Guid DepositPolicyId { get; private set; }
    public int DepositVersionNumber { get; private set; }
    public decimal DepositAmount { get; private set; }
    public int? EstimatedPoleCount { get; private set; }
    public decimal? IndicativeTotalAmount { get; private set; }
    public DateTimeOffset EvaluatedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    // Dynamic pricing & distance snapshot (v3_survey_pricing_configs + Geoapify)
    public Guid? PricingConfigId { get; private set; }
    public int? PricingConfigVersion { get; private set; }
    public decimal? DistanceKm { get; private set; }
    public string? DistanceSource { get; private set; }
    public decimal? MinimumTripFee { get; private set; }
    public decimal? TravelFee { get; private set; }
    public decimal? DepositServicePart { get; private set; }
    public decimal? EstimatedServiceFee { get; private set; }
    public string? OverrideReason { get; private set; }
    public Guid? OverriddenBy { get; private set; }
    public DateTimeOffset? OverriddenAt { get; private set; }

    public static SurveyRequestQuoteSnapshot Create(
        Guid id,
        Guid surveyRequestId,
        Guid businessPolicyVersionId,
        string policyFingerprint,
        Guid surveyServiceRevisionId,
        int surveyServiceRevisionVersion,
        Guid priceVersionId,
        int priceVersionNumber,
        decimal pricePerPole,
        string currency,
        Guid depositPolicyId,
        int depositVersionNumber,
        decimal depositAmount,
        int? estimatedPoleCount,
        DateTimeOffset evaluatedAt,
        DateTimeOffset createdAt,
        Guid? pricingConfigId = null,
        int? pricingConfigVersion = null,
        decimal? distanceKm = null,
        string? distanceSource = null,
        decimal? minimumTripFee = null,
        decimal? travelFee = null,
        decimal? depositServicePart = null,
        decimal? estimatedServiceFee = null,
        decimal? indicativeTotalAmountOverride = null)
    {
        DomainGuard.NotEmpty(id, nameof(id));
        DomainGuard.NotEmpty(surveyRequestId, nameof(surveyRequestId));
        DomainGuard.NotEmpty(businessPolicyVersionId, nameof(businessPolicyVersionId));
        DomainGuard.NotEmpty(surveyServiceRevisionId, nameof(surveyServiceRevisionId));
        DomainGuard.NotEmpty(priceVersionId, nameof(priceVersionId));
        DomainGuard.NotEmpty(depositPolicyId, nameof(depositPolicyId));
        DomainGuard.Utc(evaluatedAt, nameof(evaluatedAt));
        DomainGuard.Utc(createdAt, nameof(createdAt));

        var validatedPrice = PolicyValidationGuard.ValidatePositiveWholeVnd(pricePerPole, nameof(pricePerPole));
        var validatedDeposit = PolicyValidationGuard.ValidatePositiveWholeVnd(depositAmount, nameof(depositAmount));
        var validatedCurrency = PolicyValidationGuard.ValidateVndCurrency(CurrencyCode.Create(currency), nameof(currency));
        var normalizedFingerprint = PolicyValidationGuard.NormalizeRequired(policyFingerprint, 64, nameof(policyFingerprint));

        if (estimatedPoleCount.HasValue && estimatedPoleCount.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(estimatedPoleCount),
                "Estimated pole count must be positive when provided.");
        }

        if (distanceKm.HasValue && distanceKm.Value < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(distanceKm), "Distance km cannot be negative.");
        }

        if (minimumTripFee.HasValue)
            PolicyValidationGuard.ValidatePositiveWholeVnd(minimumTripFee.Value, nameof(minimumTripFee));
        if (travelFee.HasValue && (travelFee.Value < 0m || travelFee.Value != decimal.Truncate(travelFee.Value)))
            throw new ArgumentOutOfRangeException(nameof(travelFee), "Travel fee must be a non-negative whole VND value.");
        if (depositServicePart.HasValue)
            PolicyValidationGuard.ValidatePositiveWholeVnd(depositServicePart.Value, nameof(depositServicePart));
        if (estimatedServiceFee.HasValue)
            PolicyValidationGuard.ValidatePositiveWholeVnd(estimatedServiceFee.Value, nameof(estimatedServiceFee));

        var normalizedDistanceSource = PolicyValidationGuard.NormalizeOptional(distanceSource, 32, nameof(distanceSource));

        decimal? indicativeTotal = indicativeTotalAmountOverride;
        if (!indicativeTotal.HasValue && estimatedPoleCount.HasValue)
        {
            indicativeTotal = estimatedPoleCount.Value * validatedPrice;
        }

        return new SurveyRequestQuoteSnapshot
        {
            Id = id,
            SurveyRequestId = surveyRequestId,
            BusinessPolicyVersionId = businessPolicyVersionId,
            PolicyFingerprint = normalizedFingerprint,
            SurveyServiceRevisionId = surveyServiceRevisionId,
            SurveyServiceRevisionVersion = surveyServiceRevisionVersion,
            PriceVersionId = priceVersionId,
            PriceVersionNumber = priceVersionNumber,
            PricePerPole = validatedPrice,
            Currency = validatedCurrency,
            DepositPolicyId = depositPolicyId,
            DepositVersionNumber = depositVersionNumber,
            DepositAmount = validatedDeposit,
            EstimatedPoleCount = estimatedPoleCount,
            IndicativeTotalAmount = indicativeTotal,
            EvaluatedAt = evaluatedAt,
            CreatedAt = createdAt,
            PricingConfigId = pricingConfigId,
            PricingConfigVersion = pricingConfigVersion,
            DistanceKm = distanceKm,
            DistanceSource = normalizedDistanceSource,
            MinimumTripFee = minimumTripFee,
            TravelFee = travelFee,
            DepositServicePart = depositServicePart,
            EstimatedServiceFee = estimatedServiceFee
        };
    }

    public void ApplyAdminPricingOverride(
        Guid? pricingConfigId,
        int? pricingConfigVersion,
        decimal pricePerPole,
        decimal distanceKm,
        decimal minimumTripFee,
        decimal travelFee,
        decimal depositServicePart,
        decimal depositAmount,
        decimal estimatedServiceFee,
        decimal indicativeTotalAmount,
        string reason,
        Guid overriddenBy,
        DateTimeOffset overriddenAt)
    {
        DomainGuard.NotEmpty(overriddenBy, nameof(overriddenBy));
        DomainGuard.Utc(overriddenAt, nameof(overriddenAt));

        var validatedPrice = PolicyValidationGuard.ValidatePositiveWholeVnd(pricePerPole, nameof(pricePerPole));
        var validatedMinTrip = PolicyValidationGuard.ValidatePositiveWholeVnd(minimumTripFee, nameof(minimumTripFee));
        var validatedDepositPart = PolicyValidationGuard.ValidatePositiveWholeVnd(depositServicePart, nameof(depositServicePart));
        var validatedDeposit = PolicyValidationGuard.ValidatePositiveWholeVnd(depositAmount, nameof(depositAmount));
        var validatedServiceFee = PolicyValidationGuard.ValidatePositiveWholeVnd(estimatedServiceFee, nameof(estimatedServiceFee));
        var validatedTotal = PolicyValidationGuard.ValidatePositiveWholeVnd(indicativeTotalAmount, nameof(indicativeTotalAmount));
        if (distanceKm < 0m)
            throw new ArgumentOutOfRangeException(nameof(distanceKm), "Distance km cannot be negative.");
        if (travelFee < 0m || travelFee != decimal.Truncate(travelFee))
            throw new ArgumentOutOfRangeException(nameof(travelFee), "Travel fee must be a non-negative whole VND value.");

        var normalizedReason = PolicyValidationGuard.NormalizeRequired(reason, 500, nameof(reason));

        PricingConfigId = pricingConfigId;
        PricingConfigVersion = pricingConfigVersion;
        PricePerPole = validatedPrice;
        DistanceKm = Math.Round(distanceKm, 1, MidpointRounding.AwayFromZero);
        DistanceSource = "MANUAL_OVERRIDE";
        MinimumTripFee = validatedMinTrip;
        TravelFee = travelFee;
        DepositServicePart = validatedDepositPart;
        DepositAmount = validatedDeposit;
        EstimatedServiceFee = validatedServiceFee;
        IndicativeTotalAmount = validatedTotal;
        EvaluatedAt = overriddenAt;
        OverrideReason = normalizedReason;
        OverriddenBy = overriddenBy;
        OverriddenAt = overriddenAt;
    }
}
