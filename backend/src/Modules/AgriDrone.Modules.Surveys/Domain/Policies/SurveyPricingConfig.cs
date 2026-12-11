using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class SurveyPricingConfig : Entity
{
    public const string SectionAll = "ALL";
    public const string SectionServicePricing = "SERVICE_PRICING";
    public const string SectionTravel = "TRAVEL";
    public const string SectionOperationalWindows = "OPERATIONAL_WINDOWS";
    public const string SectionOperatingCosts = "OPERATING_COSTS";

    private static readonly HashSet<string> AllowedSections = new(StringComparer.Ordinal)
    {
        SectionAll,
        SectionServicePricing,
        SectionTravel,
        SectionOperationalWindows,
        SectionOperatingCosts
    };

    private SurveyPricingConfig() { }

    public int VersionNumber { get; private set; }
    public Guid? PredecessorVersionId { get; private set; }
    public string ChangedSection { get; private set; } = SectionAll;

    // 1. Hub & Travel
    public double HubLatitude { get; private set; }
    public double HubLongitude { get; private set; }
    public decimal FreeRadiusKm { get; private set; }
    public decimal TravelRatePerKm { get; private set; }
    public decimal LongDistanceThresholdKm { get; private set; }
    public decimal LongDistanceSurcharge { get; private set; }
    public decimal MaxServiceRadiusKm { get; private set; }

    // 2. Service Pricing & Deposit
    public decimal PricePerPole { get; private set; }
    public decimal MinTripFeeMap { get; private set; }
    public decimal MinTripFeeCombo { get; private set; }
    public decimal DepositRateOnFloor { get; private set; }

    // 3. Operational Windows (Admin dynamic config)
    public int CancellationCutoffHours { get; private set; }
    public int HealthClaimWindowDays { get; private set; }
    public int MapClaimWindowDays { get; private set; }
    public int ReflightScheduleWindowDays { get; private set; }

    // 4. Manager Compensation & Operating Costs (Dashboard)
    public decimal ManagerCommissionRate { get; private set; }
    public decimal LocalCarFuelAllowance { get; private set; }
    public decimal MonthlyFixedCost { get; private set; }
    public decimal ReflightReservePerFlight { get; private set; }

    // Versioning & Audit
    public string Currency { get; private set; } = null!;
    public DateTimeOffset EffectiveFrom { get; private set; }
    public DateTimeOffset? EffectiveTo { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string ReasonCode { get; private set; } = null!;
    public string? EvidenceReference { get; private set; }

    public int RawImageRetentionDays => Math.Max(HealthClaimWindowDays, MapClaimWindowDays);

    public static SurveyPricingConfig Create(
        Guid id,
        int versionNumber,
        Guid? predecessorVersionId,
        double hubLatitude,
        double hubLongitude,
        decimal pricePerPole,
        decimal minTripFeeMap,
        decimal minTripFeeCombo,
        decimal freeRadiusKm,
        decimal travelRatePerKm,
        decimal longDistanceThresholdKm,
        decimal longDistanceSurcharge,
        decimal maxServiceRadiusKm,
        decimal depositRateOnFloor,
        int cancellationCutoffHours,
        int healthClaimWindowDays,
        int mapClaimWindowDays,
        int reflightScheduleWindowDays,
        decimal managerCommissionRate,
        decimal localCarFuelAllowance,
        decimal monthlyFixedCost,
        decimal reflightReservePerFlight,
        DateTimeOffset effectiveFrom,
        Guid createdBy,
        DateTimeOffset createdAt,
        string reasonCode,
        string? evidenceReference = null,
        string changedSection = SectionAll)
    {
        DomainGuard.NotEmpty(id, nameof(id));
        DomainGuard.NotEmpty(createdBy, nameof(createdBy));
        DomainGuard.Utc(effectiveFrom, nameof(effectiveFrom));
        DomainGuard.Utc(createdAt, nameof(createdAt));
        PolicyValidationGuard.ValidateVersionAndPredecessor(id, versionNumber, predecessorVersionId);

        if (hubLatitude is < -90.0 or > 90.0)
            throw new ArgumentOutOfRangeException(nameof(hubLatitude), "Hub latitude must be between -90 and 90.");
        if (hubLongitude is < -180.0 or > 180.0)
            throw new ArgumentOutOfRangeException(nameof(hubLongitude), "Hub longitude must be between -180 and 180.");

        ValidateWholeVndPositive(pricePerPole, nameof(pricePerPole));
        ValidateWholeVndPositive(minTripFeeMap, nameof(minTripFeeMap));
        ValidateWholeVndPositive(minTripFeeCombo, nameof(minTripFeeCombo));

        ValidateWholeVndNonNegative(travelRatePerKm, nameof(travelRatePerKm));
        ValidateWholeVndNonNegative(longDistanceSurcharge, nameof(longDistanceSurcharge));
        ValidateWholeVndNonNegative(localCarFuelAllowance, nameof(localCarFuelAllowance));
        ValidateWholeVndNonNegative(monthlyFixedCost, nameof(monthlyFixedCost));
        ValidateWholeVndNonNegative(reflightReservePerFlight, nameof(reflightReservePerFlight));

        if (freeRadiusKm < 0m)
            throw new ArgumentOutOfRangeException(nameof(freeRadiusKm), "Free radius cannot be negative.");
        if (longDistanceThresholdKm < freeRadiusKm)
            throw new ArgumentOutOfRangeException(nameof(longDistanceThresholdKm), "Long distance threshold must be >= free radius.");
        if (maxServiceRadiusKm < longDistanceThresholdKm)
            throw new ArgumentOutOfRangeException(nameof(maxServiceRadiusKm), "Max service radius must be >= long distance threshold.");

        if (depositRateOnFloor is <= 0m or > 1m)
            throw new ArgumentOutOfRangeException(nameof(depositRateOnFloor), "Deposit rate must be in (0, 1].");
        if (managerCommissionRate is < 0m or > 1m)
            throw new ArgumentOutOfRangeException(nameof(managerCommissionRate), "Manager commission rate must be in [0, 1].");

        if (cancellationCutoffHours is < 0 or > 168)
            throw new ArgumentOutOfRangeException(nameof(cancellationCutoffHours), "Cancellation cutoff must be between 0 and 168 hours.");
        if (healthClaimWindowDays is < 1 or > 365)
            throw new ArgumentOutOfRangeException(nameof(healthClaimWindowDays), "Health claim window must be between 1 and 365 days.");
        if (mapClaimWindowDays is < 1 or > 365)
            throw new ArgumentOutOfRangeException(nameof(mapClaimWindowDays), "Map claim window must be between 1 and 365 days.");
        if (reflightScheduleWindowDays is < 1 or > 90)
            throw new ArgumentOutOfRangeException(nameof(reflightScheduleWindowDays), "Reflight schedule window must be between 1 and 90 days.");

        var normalizedReason = PolicyValidationGuard.NormalizeRequired(reasonCode, 100, nameof(reasonCode));
        var normalizedEvidence = PolicyValidationGuard.NormalizeOptional(evidenceReference, 500, nameof(evidenceReference));
        var normalizedSection = string.IsNullOrWhiteSpace(changedSection)
            ? SectionAll
            : changedSection.Trim().ToUpperInvariant();
        if (!AllowedSections.Contains(normalizedSection))
            throw new ArgumentOutOfRangeException(nameof(changedSection), $"Unsupported pricing config section '{changedSection}'.");

        return new SurveyPricingConfig
        {
            Id = id,
            VersionNumber = versionNumber,
            PredecessorVersionId = predecessorVersionId,
            ChangedSection = normalizedSection,
            HubLatitude = hubLatitude,
            HubLongitude = hubLongitude,
            PricePerPole = pricePerPole,
            MinTripFeeMap = minTripFeeMap,
            MinTripFeeCombo = minTripFeeCombo,
            FreeRadiusKm = freeRadiusKm,
            TravelRatePerKm = travelRatePerKm,
            LongDistanceThresholdKm = longDistanceThresholdKm,
            LongDistanceSurcharge = longDistanceSurcharge,
            MaxServiceRadiusKm = maxServiceRadiusKm,
            DepositRateOnFloor = depositRateOnFloor,
            CancellationCutoffHours = cancellationCutoffHours,
            HealthClaimWindowDays = healthClaimWindowDays,
            MapClaimWindowDays = mapClaimWindowDays,
            ReflightScheduleWindowDays = reflightScheduleWindowDays,
            ManagerCommissionRate = managerCommissionRate,
            LocalCarFuelAllowance = localCarFuelAllowance,
            MonthlyFixedCost = monthlyFixedCost,
            ReflightReservePerFlight = reflightReservePerFlight,
            Currency = "VND",
            EffectiveFrom = effectiveFrom,
            EffectiveTo = null,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            ReasonCode = normalizedReason,
            EvidenceReference = normalizedEvidence
        };
    }

    public void CloseAt(DateTimeOffset effectiveTo)
    {
        DomainGuard.Utc(effectiveTo, nameof(effectiveTo));
        if (EffectiveTo.HasValue)
        {
            throw new SurveyDomainException(
                PolicyDomainErrorCodes.WindowAlreadyClosed,
                "A closed pricing config version cannot be changed.");
        }

        if (effectiveTo <= EffectiveFrom)
        {
            throw new SurveyDomainException(
                PolicyDomainErrorCodes.InvalidEffectiveWindow,
                "Pricing config effective end must be after its start.");
        }

        EffectiveTo = effectiveTo;
    }

    private static void ValidateWholeVndPositive(decimal value, string paramName)
    {
        if (value <= 0m || value != decimal.Truncate(value))
            throw new ArgumentOutOfRangeException(paramName, "Amount must be a positive whole VND value.");
    }

    private static void ValidateWholeVndNonNegative(decimal value, string paramName)
    {
        if (value < 0m || value != decimal.Truncate(value))
            throw new ArgumentOutOfRangeException(paramName, "Amount must be a non-negative whole VND value.");
    }
}

