using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed class SurveyOrder : AggregateRoot
{
    public const decimal DefaultBaselineDepositAmountVnd = 5_000m;
    public const decimal DefaultComboDiscountPercentage = 20.00m;

    private static readonly Dictionary<SurveyOrderStatus, IReadOnlySet<SurveyOrderStatus>>
        AllowedTransitions = new Dictionary<SurveyOrderStatus, IReadOnlySet<SurveyOrderStatus>>
        {
            [SurveyOrderStatus.PendingBoundaryVerification] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingBaselineAppointment,
                SurveyOrderStatus.AwaitingPricing,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingBaselineAppointment] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingBaselineDeposit,
                SurveyOrderStatus.BaselineReady,
                SurveyOrderStatus.AwaitingBoundaryCapture,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingBaselineDeposit] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.BaselineReady,
                SurveyOrderStatus.AwaitingBaselineAppointment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingBoundaryCapture] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.BaselineReady,
                SurveyOrderStatus.AwaitingBaselineAppointment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.BaselineReady] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.BaselineInProgress,
                SurveyOrderStatus.AwaitingBaselineDeposit,
                SurveyOrderStatus.AwaitingBaselineAppointment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.BaselineInProgress] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingBaselineReview
            },
            [SurveyOrderStatus.AwaitingBaselineReview] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingPricing,
                SurveyOrderStatus.AwaitingPaidAppointment
            },
            [SurveyOrderStatus.AwaitingPricing] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingPaidAppointment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingPaidAppointment] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingPayment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingPayment] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingPaidAppointment,
                SurveyOrderStatus.ReadyForPaidService,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.ReadyForPaidService] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.InProgress,
                SurveyOrderStatus.AwaitingPayment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.InProgress] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.PendingReview
            },
            [SurveyOrderStatus.PendingReview] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.Completed
            },
            [SurveyOrderStatus.AwaitingAppointment] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingDeposit,
                SurveyOrderStatus.ReadyForCapture,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingDeposit] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.ReadyForCapture,
                SurveyOrderStatus.AwaitingAppointment,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.ReadyForCapture] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.Capturing,
                SurveyOrderStatus.AwaitingAppointment,
                SurveyOrderStatus.AwaitingDeposit,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.Capturing] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingCaptureUpload,
                SurveyOrderStatus.AwaitingReflightDecision
            },
            [SurveyOrderStatus.AwaitingCaptureUpload] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingInputReview,
                SurveyOrderStatus.AwaitingReflightDecision,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingInputReview] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingCaptureUpload,
                SurveyOrderStatus.AwaitingProcessing,
                SurveyOrderStatus.AwaitingReflightDecision,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingProcessing] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.Processing,
                SurveyOrderStatus.AwaitingReflightDecision,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.Processing] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingSettlement,
                SurveyOrderStatus.AwaitingReflightDecision,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingReflightDecision] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.AwaitingAppointment,
                SurveyOrderStatus.AwaitingDeposit,
                SurveyOrderStatus.ReadyForCapture,
                SurveyOrderStatus.Cancelled
            },
            [SurveyOrderStatus.AwaitingSettlement] = new HashSet<SurveyOrderStatus>
            {
                SurveyOrderStatus.Completed,
                SurveyOrderStatus.Cancelled
            }
        };

    private SurveyOrder() { }

    public ContractScope Scope { get; private set; } = ContractScope.Legacy;
    public Guid? BusinessPolicyVersionId { get; private set; }
    public string OrderNumber { get; private set; } = null!;
    public Guid TenantId { get; private set; }
    public Guid FarmId { get; private set; }
    public Guid SurveyRequestId { get; private set; }
    public Guid? AssignedSystemManagerProfileId { get; private set; }
    public Guid SurveyServiceId { get; private set; }
    public Guid? SurveyServicePriceId { get; private set; }
    public ConfirmedSurveyPoleCount? ConfirmedSurveyPoleCount { get; private set; }
    public PricePerPole? PricePerPoleSnapshot { get; private set; }
    public Guid? OriginalSurveyServicePriceId { get; private set; }
    public ConfirmedSurveyPoleCount? OriginalConfirmedPoleCount { get; private set; }
    public PricePerPole? OriginalPricePerPoleSnapshot { get; private set; }
    public decimal? OriginalFinalPrice { get; private set; }
    public Guid? FarmBoundaryVersionId { get; private set; }
    public Guid? FarmBaseMapVersionId { get; private set; }
    public Guid? BaselineMapVersionId { get; private set; }
    public Guid? VerifiedPoleCountSnapshotId { get; private set; }
    public int? VerifiedBillablePoleCount { get; private set; }
    public Guid? CountVerifiedBy { get; private set; }
    public DateTimeOffset? CountVerifiedAt { get; private set; }
    public Guid? BoundaryCaptureSessionId { get; private set; }
    public Guid? BaselineRoutePlanId { get; private set; }
    public SurveyPoleCountSource? PoleCountSource { get; private set; }
    public string? PoleCountEvidenceReference { get; private set; }
    public Guid? PoleCountConfirmedBy { get; private set; }
    public DateTimeOffset? PoleCountConfirmedAt { get; private set; }
    public Guid? PricingConfirmedBy { get; private set; }
    public DateTimeOffset? PricingConfirmedAt { get; private set; }
    public Guid? CurrentInvoiceRevisionId { get; private set; }
    public Guid? CurrentApprovedResultRevisionId { get; private set; }
    public SurveyInvoiceRevision? CurrentInvoiceRevision { get; private set; }
    public SurveyInternalApprovedResultRevision? CurrentApprovedResultRevision { get; private set; }
    public ICollection<SurveyInvoiceRevision> InvoiceRevisions { get; private set; } = [];
    public ICollection<SurveyInternalApprovedResultRevision> ApprovedResultRevisions { get; private set; } = [];

    // Legacy compatibility only. Target writes never populate these fields.
    public decimal? ConfirmedSurveyAreaHa { get; private set; }
    public decimal? PricePerHaSnapshot { get; private set; }

    public string? Currency { get; private set; }
    public decimal? FinalPrice { get; private set; }
    public SurveyPaymentStatus DepositPaymentStatus { get; private set; } = SurveyPaymentStatus.Pending;
    public decimal DepositAmount { get; private set; } = DefaultBaselineDepositAmountVnd;
    public decimal? ComboDiscountPercentage { get; private set; }
    // Registration v2.6. Legacy orders retain their original commercial terms.
    public bool PostFlightSettlement { get; private set; }
    public Guid? BookedServicePriceId { get; private set; }
    public decimal? BookedPricePerPole { get; private set; }
    public decimal? BookedMappingPricePerPole { get; private set; }
    public decimal? BookedPlantHealthPricePerPole { get; private set; }
    public int? ConfirmedMappingPoleCount { get; private set; }
    public int? ConfirmedPlantHealthPoleCount { get; private set; }
    public decimal? MappingSubtotal { get; private set; }
    public decimal? PlantHealthSubtotal { get; private set; }
    public decimal? ComboDiscountAmount { get; private set; }
    public bool UsesComponentPricing => BookedMappingPricePerPole.HasValue && BookedPlantHealthPricePerPole.HasValue;
    public SurveyServiceType? BookedServiceType { get; private set; }
    public DateTimeOffset? ServiceReviewedAt { get; private set; }
    public decimal? RemainingAmount { get; private set; }
    public Guid? DepositPaymentId { get; private set; }
    public Guid? DepositObligationId { get; private set; }
    public DateTimeOffset? DepositConfirmedAt { get; private set; }
    public DateTimeOffset? LastOwnerConfirmedCaptureStartAt { get; private set; }
    public Guid? ScopeConfirmedBy { get; private set; }
    public DateTimeOffset? ScopeConfirmedAt { get; private set; }
    public SurveyScopeType ScopeType { get; private set; } = SurveyScopeType.FarmWide;
    public bool RequiresBaselineMapping { get; private set; }
    public Guid? PreviousCompatibleOrderId { get; private set; }
    public string? PreviousOrderCompatibilityPolicyVersion { get; private set; }
    public string? PreviousOrderCompatibilityReason { get; private set; }
    public SurveyOrderStatus Status { get; private set; }
    public uint Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public SurveyRequest SurveyRequest { get; private set; } = null!;
    public SurveyService SurveyService { get; private set; } = null!;
    public SurveyServicePrice? SurveyServicePrice { get; private set; }
    public SurveyOrder? PreviousCompatibleOrder { get; private set; }
    public ICollection<SurveyAppointment> Appointments { get; private set; } = [];
    public ICollection<SurveyPayment> Payments { get; private set; } = [];
    public ICollection<SurveyOrderZoneScope> ZoneScopes { get; private set; } = [];

    public static SurveyOrder Create(
        string orderNumber,
        Guid tenantId,
        Guid farmId,
        Guid surveyRequestId,
        Guid surveyServiceId,
        bool requiresBaselineMapping,
        Guid? previousCompatibleOrderId,
        string previousOrderCompatibilityPolicyVersion,
        string previousOrderCompatibilityReason,
        DateTimeOffset createdAt,
        decimal? customDepositAmount = null,
        decimal? customComboDiscountPercentage = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderNumber);
        DomainGuard.NotEmpty(tenantId);
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(surveyRequestId);
        DomainGuard.NotEmpty(surveyServiceId);
        DomainGuard.Utc(createdAt);

        var resolvedDepositAmount = customDepositAmount ?? (requiresBaselineMapping
            ? DefaultBaselineDepositAmountVnd
            : 0m);

        if (resolvedDepositAmount < 0m || resolvedDepositAmount != decimal.Truncate(resolvedDepositAmount))
        {
            throw new ArgumentOutOfRangeException(
                nameof(customDepositAmount),
                "Deposit amount must be a non-negative whole VND amount.");
        }

        var resolvedDiscountPercentage = customComboDiscountPercentage ?? (requiresBaselineMapping
            ? DefaultComboDiscountPercentage
            : (decimal?)null);
        if (resolvedDiscountPercentage.HasValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(resolvedDiscountPercentage.Value);
            resolvedDiscountPercentage = decimal.Round(resolvedDiscountPercentage.Value, 2, MidpointRounding.AwayFromZero);
        }

        if (resolvedDiscountPercentage.HasValue && (resolvedDiscountPercentage.Value < 0m || resolvedDiscountPercentage.Value >= 100m))
        {
            throw new ArgumentOutOfRangeException(
                nameof(customComboDiscountPercentage),
                "Combo discount percentage must be at least 0 and less than 100.");
        }

        if (orderNumber.Trim().Length > 40)
        {
            throw new ArgumentOutOfRangeException(
                nameof(orderNumber),
                "Order number cannot exceed 40 characters.");
        }

        if (previousCompatibleOrderId == Guid.Empty)
        {
            throw new ArgumentException(
                "Previous compatible order identifier cannot be empty.",
                nameof(previousCompatibleOrderId));
        }

        var compatibilityPolicyVersion = NormalizeCompatibilityValue(
            previousOrderCompatibilityPolicyVersion,
            100,
            nameof(previousOrderCompatibilityPolicyVersion));
        var compatibilityReason = NormalizeCompatibilityValue(
            previousOrderCompatibilityReason,
            100,
            nameof(previousOrderCompatibilityReason));

        return new SurveyOrder
        {
            Id = Guid.NewGuid(),
            OrderNumber = orderNumber.Trim(),
            TenantId = tenantId,
            FarmId = farmId,
            SurveyRequestId = surveyRequestId,
            SurveyServiceId = surveyServiceId,
            RequiresBaselineMapping = requiresBaselineMapping,
            PreviousCompatibleOrderId = previousCompatibleOrderId,
            PreviousOrderCompatibilityPolicyVersion =
                compatibilityPolicyVersion,
            PreviousOrderCompatibilityReason = compatibilityReason,
            Status = requiresBaselineMapping
                ? SurveyOrderStatus.AwaitingBaselineAppointment
                : SurveyOrderStatus.PendingBoundaryVerification,
            DepositPaymentStatus = resolvedDepositAmount > 0m
                ? SurveyPaymentStatus.Pending
                : SurveyPaymentStatus.Paid,
            DepositAmount = resolvedDepositAmount,
            ComboDiscountPercentage = resolvedDiscountPercentage,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
    }

    public static SurveyOrder CreateV3(
        string orderNumber,
        Guid tenantId,
        Guid farmId,
        Guid surveyRequestId,
        Guid surveyServiceId,
        ResolvedSurveyCommercialSnapshot snapshot,
        bool requiresBaselineMapping,
        Guid? farmBaseMapVersionId = null,
        Guid? previousCompatibleOrderId = null,
        string? previousOrderCompatibilityPolicyVersion = null,
        string? previousOrderCompatibilityReason = null,
        DateTimeOffset createdAt = default,
        SurveyOrderStatus initialStatus = SurveyOrderStatus.AwaitingBaselineAppointment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(orderNumber);
        DomainGuard.NotEmpty(tenantId);
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(surveyRequestId);
        DomainGuard.NotEmpty(surveyServiceId);
        DomainGuard.Utc(createdAt);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (orderNumber.Trim().Length > 40)
        {
            throw new ArgumentOutOfRangeException(
                nameof(orderNumber),
                "Order number cannot exceed 40 characters.");
        }

        if (!requiresBaselineMapping)
        {
            if (!farmBaseMapVersionId.HasValue || farmBaseMapVersionId.Value == Guid.Empty)
            {
                throw new ArgumentException(
                    "Follow-up survey order that does not require baseline mapping must pin an existing delivered baseline map version.",
                    nameof(farmBaseMapVersionId));
            }
        }
        else
        {
            if (farmBaseMapVersionId.HasValue)
            {
                throw new ArgumentException(
                    "Survey order requiring baseline mapping cannot have a baseline map version pinned at creation.",
                    nameof(farmBaseMapVersionId));
            }
        }

        string? compatibilityPolicyVersion = null;
        string? compatibilityReason = null;
        if (previousCompatibleOrderId.HasValue)
        {
            if (previousCompatibleOrderId.Value == Guid.Empty)
            {
                throw new ArgumentException(
                    "Previous compatible order identifier cannot be empty.",
                    nameof(previousCompatibleOrderId));
            }

            if (previousOrderCompatibilityPolicyVersion is not null)
            {
                compatibilityPolicyVersion = NormalizeCompatibilityValue(
                    previousOrderCompatibilityPolicyVersion,
                    100,
                    nameof(previousOrderCompatibilityPolicyVersion));
            }

            if (previousOrderCompatibilityReason is not null)
            {
                compatibilityReason = NormalizeCompatibilityValue(
                    previousOrderCompatibilityReason,
                    100,
                    nameof(previousOrderCompatibilityReason));
            }
        }

        return new SurveyOrder
        {
            Id = Guid.NewGuid(),
            Scope = ContractScope.V3,
            BusinessPolicyVersionId = snapshot.BusinessPolicyVersionId,
            OrderNumber = orderNumber.Trim(),
            TenantId = tenantId,
            FarmId = farmId,
            SurveyRequestId = surveyRequestId,
            SurveyServiceId = surveyServiceId,
            SurveyServicePriceId = snapshot.PriceVersionId,
            PricePerPoleSnapshot = PricePerPole.Create(snapshot.PricePerPole),
            Currency = snapshot.Currency,
            DepositAmount = snapshot.DepositAmount,
            DepositPaymentStatus = SurveyPaymentStatus.Pending,
            RequiresBaselineMapping = requiresBaselineMapping,
            FarmBaseMapVersionId = farmBaseMapVersionId,
            PreviousCompatibleOrderId = previousCompatibleOrderId,
            PreviousOrderCompatibilityPolicyVersion = compatibilityPolicyVersion,
            PreviousOrderCompatibilityReason = compatibilityReason,
            Status = initialStatus,
            ScopeType = SurveyScopeType.FarmWide,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
    }

    public static bool CanTransition(SurveyOrderStatus from, SurveyOrderStatus to) =>
        AllowedTransitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public void EnablePostFlightSettlement(SurveyServiceType serviceType, Guid priceId, decimal pricePerPole,
        decimal? mappingPricePerPole = null, decimal? plantHealthPricePerPole = null)
    {
        if (Scope != ContractScope.Legacy)
            throw new InvalidOperationException("V3 orders use their pinned commercial snapshot and capture/settlement lifecycle.");
        if (PostFlightSettlement || FinalPrice.HasValue || Payments.Count != 0)
            throw new InvalidOperationException("Commercial terms must be frozen once, before payment or pricing.");
        if (DepositAmount <= 0m)
            throw new InvalidOperationException("Registration v2.6 requires a positive shared pre-flight deposit.");
        DomainGuard.NotEmpty(priceId);
        _ = PricePerPole.Create(pricePerPole);
        if (serviceType == SurveyServiceType.HarvestReadiness)
            throw new InvalidOperationException("Harvest Readiness is outside registration v2.6.");
        if (mappingPricePerPole.HasValue != plantHealthPricePerPole.HasValue ||
            (mappingPricePerPole.HasValue &&
             (mappingPricePerPole <= 0m || plantHealthPricePerPole <= 0m ||
              mappingPricePerPole != decimal.Truncate(mappingPricePerPole.Value) ||
              plantHealthPricePerPole != decimal.Truncate(plantHealthPricePerPole!.Value) ||
              mappingPricePerPole + plantHealthPricePerPole != pricePerPole)))
            throw new ArgumentException("Both positive whole-VND component rates must sum to the booked combined rate.");
        BookedMappingPricePerPole = mappingPricePerPole;
        BookedPlantHealthPricePerPole = plantHealthPricePerPole;
        PostFlightSettlement = true;
        BookedServicePriceId = priceId;
        BookedPricePerPole = pricePerPole;
        BookedServiceType = serviceType;
        // Preserve the discount snapshot resolved at approval for this first/Follow-up Combo order.
    }

    public void RecordReviewedServicePublication(DateTimeOffset occurredAt)
    {
        if (PostFlightSettlement)
        {
            ApplyPostFlightTransition(SurveyOrderStatus.PendingReview, SurveyOrderStatus.AwaitingPricing, occurredAt);
            ServiceReviewedAt = occurredAt;
        }
        else
            Complete(occurredAt);
    }

    private void ApplyPostFlightTransition(SurveyOrderStatus from, SurveyOrderStatus to, DateTimeOffset occurredAt)
    {
        if (Status != from)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Order in state '{Status}' cannot transition to '{to}'.");
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);
        ApplyTransition(to, occurredAt);
    }

    public static bool CanTransition(SurveyOrderStatus from, SurveyOrderStatus to, ContractScope scope)
    {
        if (scope == ContractScope.Legacy)
        {
            return IsLegacyStatus(from) && IsLegacyStatus(to) && CanTransition(from, to);
        }

        return IsV3Status(from) && IsV3Status(to) && CanTransition(from, to);
    }

    public static bool IsV3Status(SurveyOrderStatus status) =>
        status is SurveyOrderStatus.AwaitingAppointment
            or SurveyOrderStatus.AwaitingDeposit
            or SurveyOrderStatus.ReadyForCapture
            or SurveyOrderStatus.Capturing
            or SurveyOrderStatus.AwaitingCaptureUpload
            or SurveyOrderStatus.AwaitingInputReview
            or SurveyOrderStatus.AwaitingProcessing
            or SurveyOrderStatus.Processing
            or SurveyOrderStatus.AwaitingReflightDecision
            or SurveyOrderStatus.AwaitingSettlement
            or SurveyOrderStatus.Completed
            or SurveyOrderStatus.Cancelled;

    public static bool IsLegacyStatus(SurveyOrderStatus status) =>
        status is SurveyOrderStatus.PendingBoundaryVerification
            or SurveyOrderStatus.AwaitingBaselineAppointment
            or SurveyOrderStatus.AwaitingBaselineDeposit
            or SurveyOrderStatus.AwaitingBoundaryCapture
            or SurveyOrderStatus.BaselineReady
            or SurveyOrderStatus.BaselineInProgress
            or SurveyOrderStatus.AwaitingBaselineReview
            or SurveyOrderStatus.AwaitingPricing
            or SurveyOrderStatus.AwaitingPaidAppointment
            or SurveyOrderStatus.AwaitingPayment
            or SurveyOrderStatus.ReadyForPaidService
            or SurveyOrderStatus.InProgress
            or SurveyOrderStatus.PendingReview
            or SurveyOrderStatus.Completed
            or SurveyOrderStatus.Cancelled;

    public static SurveyOrder CreateV3CaptureOrder(
        string orderNumber,
        Guid tenantId,
        Guid farmId,
        Guid surveyRequestId,
        Guid surveyServiceId,
        ResolvedSurveyCommercialSnapshot snapshot,
        bool requiresBaselineMapping,
        Guid? farmBaseMapVersionId = null,
        Guid? previousCompatibleOrderId = null,
        string? previousOrderCompatibilityPolicyVersion = null,
        string? previousOrderCompatibilityReason = null,
        DateTimeOffset createdAt = default)
    {
        return CreateV3(
            orderNumber,
            tenantId,
            farmId,
            surveyRequestId,
            surveyServiceId,
            snapshot,
            requiresBaselineMapping,
            farmBaseMapVersionId,
            previousCompatibleOrderId,
            previousOrderCompatibilityPolicyVersion,
            previousOrderCompatibilityReason,
            createdAt,
            initialStatus: SurveyOrderStatus.AwaitingAppointment);
    }

    public void BindDepositObligation(Guid depositObligationId)
    {
        EnsureV3Scope();
        DomainGuard.NotEmpty(depositObligationId, nameof(depositObligationId));
        if (DepositObligationId.HasValue && DepositObligationId.Value != depositObligationId)
        {
            throw new InvalidOperationException($"Deposit obligation is already bound to {DepositObligationId.Value}.");
        }
        DepositObligationId = depositObligationId;
    }

    public void ApplyV3Transition(SurveyOrderStatus target, DateTimeOffset occurredAt)
    {
        EnsureV3Scope();
        EnsureTransitionTo(target, occurredAt);
        ApplyTransition(target, occurredAt);
    }

    public void TransitionToAwaitingAppointmentV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingAppointment, occurredAt);

    public void TransitionToAwaitingDepositV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingDeposit, occurredAt);

    public void TransitionToReadyForCaptureV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.ReadyForCapture, occurredAt);

    public void RecordOwnerConfirmedCaptureStart(DateTimeOffset captureStartAt)
    {
        EnsureV3Scope();
        LastOwnerConfirmedCaptureStartAt = DomainGuard.Utc(captureStartAt);
    }

    public static bool IsDirectOwnerCancellationStatus(SurveyOrderStatus status) =>
        status is SurveyOrderStatus.AwaitingAppointment or
            SurveyOrderStatus.AwaitingDeposit or
            SurveyOrderStatus.ReadyForCapture;

    public void RecordDiseaseCaptureSchedule(DateTimeOffset occurredAt)
    {
        EnsureV3Scope();
        if (Status is not (SurveyOrderStatus.Processing or SurveyOrderStatus.ReadyForCapture) ||
            !FarmBaseMapVersionId.HasValue || !VerifiedPoleCountSnapshotId.HasValue ||
            CurrentApprovedResultRevisionId.HasValue || CurrentInvoiceRevisionId.HasValue)
        {
            throw new SurveyDomainException(
                "SurveyOrder.DiseaseCaptureNotReady",
                "Disease capture requires a verified map and an open result.");
        }

        DomainGuard.Utc(occurredAt, nameof(occurredAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(occurredAt, UpdatedAt);

        ApplyTransition(SurveyOrderStatus.ReadyForCapture, occurredAt);
    }

    public void TransitionToCapturingV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.Capturing, occurredAt);

    public void TransitionToAwaitingCaptureUploadV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingCaptureUpload, occurredAt);

    public void ReopenApprovedDiseaseCaptureUpload(DateTimeOffset occurredAt)
    {
        EnsureV3Scope();
        if (Status != SurveyOrderStatus.Processing || CurrentApprovedResultRevisionId.HasValue || CurrentInvoiceRevisionId.HasValue)
        {
            throw new SurveyDomainException(
                "SurveyOrder.DiseaseCaptureUploadClosed",
                "Only a processing order with an open result can replace disease capture input.");
        }

        DomainGuard.Utc(occurredAt, nameof(occurredAt));
        ArgumentOutOfRangeException.ThrowIfLessThan(occurredAt, UpdatedAt);
        ApplyTransition(SurveyOrderStatus.AwaitingCaptureUpload, occurredAt);
    }

    public void TransitionToAwaitingInputReviewV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingInputReview, occurredAt);

    public void TransitionToAwaitingProcessingV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingProcessing, occurredAt);

    public void TransitionToProcessingV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.Processing, occurredAt);

    public void TransitionToAwaitingReflightDecisionV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingReflightDecision, occurredAt);

    public void TransitionToAwaitingSettlementV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.AwaitingSettlement, occurredAt);

    public void TransitionToCompletedV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.Completed, occurredAt);

    public void TransitionToCancelledV3(DateTimeOffset occurredAt) =>
        ApplyV3Transition(SurveyOrderStatus.Cancelled, occurredAt);

    private void EnsureV3Scope()
    {
        if (Scope != ContractScope.V3)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Order {Id} is not in V3 scope.");
        }
    }

    public void ConfirmFlightScope(
        SurveyScopeType scopeType,
        IReadOnlyCollection<(Guid ZoneId, long ZoneVersion, NetTopologySuite.Geometries.Polygon Boundary)> zones,
        Guid confirmedBy,
        DateTimeOffset confirmedAt)
    {
        DomainGuard.NotEmpty(confirmedBy);
        DomainGuard.Utc(confirmedAt);
        ArgumentNullException.ThrowIfNull(zones);

        if (!Enum.IsDefined(scopeType) ||
            (scopeType == SurveyScopeType.FarmWide && zones.Count != 0) ||
            (scopeType == SurveyScopeType.Zones && zones.Count == 0) ||
            zones.Any(zone => zone.ZoneId == Guid.Empty) ||
            zones.Select(zone => zone.ZoneId).Distinct().Count() != zones.Count)
        {
            throw new ArgumentException("The selected Survey scope is invalid.", nameof(zones));
        }

        ZoneScopes.Clear();
        foreach (var zone in zones)
        {
            ZoneScopes.Add(SurveyOrderZoneScope.Create(
                Id, FarmId, zone.ZoneId, zone.ZoneVersion,
                zone.Boundary, confirmedAt));
        }

        ScopeType = scopeType;
        ScopeConfirmedBy = confirmedBy;
        ScopeConfirmedAt = confirmedAt;
    }

    public void AssignManager(Guid systemManagerProfileId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(systemManagerProfileId, Guid.Empty);
        AssignedSystemManagerProfileId = systemManagerProfileId;
    }

    public void EnsureVersion(uint expectedVersion)
    {
        if (Version != expectedVersion)
        {
            throw SurveyTransitionGuard.VersionConflict(
                SurveyOrderDomainErrorCodes.VersionConflict,
                expectedVersion,
                Version);
        }
    }

    public void VerifyBoundaryAndScopeForUnmappedFarm(
        Guid farmBoundaryVersionId,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        if (!RequiresBaselineMapping)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.BaselineMappingNotRequired,
                "The order does not require Baseline Mapping.");
        }

        ValidateBoundaryAndScope(farmBoundaryVersionId, verifiedBy, verifiedAt);
        EnsureCurrentOrTransitionTo(
            SurveyOrderStatus.AwaitingBaselineAppointment,
            verifiedAt);

        FarmBoundaryVersionId = farmBoundaryVersionId;
        ScopeConfirmedBy = verifiedBy;
        ScopeConfirmedAt = verifiedAt;
        ApplyCurrentOrTransition(
            SurveyOrderStatus.AwaitingBaselineAppointment,
            verifiedAt);
    }

    public void VerifyBoundaryScopeAndCurrentInventory(
        Guid farmBoundaryVersionId,
        Guid farmBaseMapVersionId,
        ConfirmedSurveyPoleCount confirmedPoleCount,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        if (RequiresBaselineMapping)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.BaselineMappingRequired,
                "The order must complete Baseline Mapping before pricing.");
        }

        ValidateBoundaryAndScope(farmBoundaryVersionId, verifiedBy, verifiedAt);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        var validatedPoleCount =
            global::AgriDrone.Modules.Surveys.Domain.ConfirmedSurveyPoleCount
                .Create(confirmedPoleCount.Value);
        if (!PostFlightSettlement) EnsureTransitionTo(SurveyOrderStatus.AwaitingPricing, verifiedAt);
        else
        {
            if (Status != SurveyOrderStatus.PendingBoundaryVerification)
                throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition, "Flight scope is already verified.");
            SurveyTransitionGuard.EnsureTimestamp(verifiedAt, UpdatedAt);
        }

        FarmBoundaryVersionId = farmBoundaryVersionId;
        FarmBaseMapVersionId = farmBaseMapVersionId;
        ConfirmedSurveyPoleCount = validatedPoleCount;
        PoleCountSource = SurveyPoleCountSource.CurrentPublishedInventory;
        PoleCountEvidenceReference = null;
        ScopeConfirmedBy = verifiedBy;
        ScopeConfirmedAt = verifiedAt;
        PoleCountConfirmedBy = verifiedBy;
        PoleCountConfirmedAt = verifiedAt;
        ApplyTransition(PostFlightSettlement ? SurveyOrderStatus.AwaitingPaidAppointment : SurveyOrderStatus.AwaitingPricing, verifiedAt);
    }

    public void VerifyBoundaryAndScope(
        Guid farmBoundaryVersionId,
        Guid? currentFarmBaseMapVersionId,
        ConfirmedSurveyPoleCount? currentConfirmedPoleCount,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        ValidateBoundaryAndScope(farmBoundaryVersionId, verifiedBy, verifiedAt);

        if (currentFarmBaseMapVersionId.HasValue !=
            currentConfirmedPoleCount.HasValue)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.BaselineSnapshotIncomplete,
                "A current base map and confirmed pole count must be supplied together.");
        }

        if (!currentFarmBaseMapVersionId.HasValue)
        {
            EnsureCurrentOrTransitionTo(
                SurveyOrderStatus.AwaitingBaselineAppointment,
                verifiedAt);

            FarmBoundaryVersionId = farmBoundaryVersionId;
            ScopeConfirmedBy = verifiedBy;
            ScopeConfirmedAt = verifiedAt;
            RequiresBaselineMapping = true;
            FarmBaseMapVersionId = null;
            ConfirmedSurveyPoleCount = null;
            PoleCountSource = null;
            PoleCountEvidenceReference = null;
            PoleCountConfirmedBy = null;
            PoleCountConfirmedAt = null;
            ApplyCurrentOrTransition(
                SurveyOrderStatus.AwaitingBaselineAppointment,
                verifiedAt);
            return;
        }

        DomainGuard.NotEmpty(currentFarmBaseMapVersionId.Value);
        var validatedPoleCount =
            global::AgriDrone.Modules.Surveys.Domain.ConfirmedSurveyPoleCount
                .Create(currentConfirmedPoleCount!.Value.Value);
        if (!PostFlightSettlement) EnsureTransitionTo(SurveyOrderStatus.AwaitingPricing, verifiedAt);
        else
        {
            if (Status != SurveyOrderStatus.PendingBoundaryVerification)
                throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition, "Flight scope is already verified.");
            SurveyTransitionGuard.EnsureTimestamp(verifiedAt, UpdatedAt);
        }

        FarmBoundaryVersionId = farmBoundaryVersionId;
        ScopeConfirmedBy = verifiedBy;
        ScopeConfirmedAt = verifiedAt;
        RequiresBaselineMapping = false;
        FarmBaseMapVersionId = currentFarmBaseMapVersionId.Value;
        ConfirmedSurveyPoleCount = validatedPoleCount;
        PoleCountSource = SurveyPoleCountSource.CurrentPublishedInventory;
        PoleCountEvidenceReference = null;
        PoleCountConfirmedBy = verifiedBy;
        PoleCountConfirmedAt = verifiedAt;
        ApplyTransition(PostFlightSettlement ? SurveyOrderStatus.AwaitingPaidAppointment : SurveyOrderStatus.AwaitingPricing, verifiedAt);
    }

    public void SetFarmBoundaryFromOrthophoto(
        Guid farmBoundaryVersionId,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        DomainGuard.NotEmpty(farmBoundaryVersionId);
        DomainGuard.NotEmpty(verifiedBy);
        DomainGuard.Utc(verifiedAt);
        SurveyTransitionGuard.EnsureTimestamp(verifiedAt, UpdatedAt);

        var canMark = Scope == ContractScope.V3
            ? RequiresBaselineMapping && Status == SurveyOrderStatus.Processing
            : Status is SurveyOrderStatus.AwaitingBaselineReview or SurveyOrderStatus.PendingBoundaryVerification;
        if (!canMark)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Order in state '{Status}' cannot set farm boundary from orthophoto.");
        }

        FarmBoundaryVersionId = farmBoundaryVersionId;
        ScopeConfirmedBy = verifiedBy;
        ScopeConfirmedAt = verifiedAt;
        UpdatedAt = verifiedAt;
        Version++;
    }

    public void RecordInitialMapApproval(
        SurveyOrderPoleCountSnapshot snapshot,
        uint expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        DomainGuard.Utc(snapshot.VerifiedAt, nameof(snapshot.VerifiedAt));
        SurveyTransitionGuard.EnsureTimestamp(snapshot.VerifiedAt, UpdatedAt);

        if (Version != expectedVersion)
        {
            throw new InvalidOperationException(
                $"Optimistic concurrency violation: order version is {Version}, expected {expectedVersion}.");
        }

        if (!RequiresBaselineMapping)
        {
            throw new InvalidOperationException("Initial map approval is only valid for first baseline orders.");
        }

        var expectedStatus = Scope == ContractScope.V3
            ? SurveyOrderStatus.Processing
            : SurveyOrderStatus.AwaitingBaselineReview;
        if (Status != expectedStatus)
        {
            throw new InvalidOperationException($"Cannot record initial map approval in status '{Status}'. Must be {expectedStatus}.");
        }

        if (snapshot.RevisionNumber != 1)
        {
            throw new InvalidOperationException("Initial map approval snapshot must have revision number 1.");
        }

        if (VerifiedPoleCountSnapshotId.HasValue)
        {
            throw new InvalidOperationException("Pole count snapshot has already been verified for this survey order.");
        }

        if (snapshot.SurveyOrderId != Id)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this survey order.");
        }

        if (snapshot.TenantId != TenantId)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this tenant.");
        }

        if (snapshot.FarmId != FarmId)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this farm.");
        }

        if (FarmBoundaryVersionId.HasValue && snapshot.FarmBoundaryVersionId != FarmBoundaryVersionId.Value)
        {
            throw new InvalidOperationException("Pole count snapshot boundary version does not match survey order boundary version.");
        }

        DomainGuard.NotEmpty(snapshot.FarmBaseMapVersionId, nameof(snapshot.FarmBaseMapVersionId));

        BaselineMapVersionId = snapshot.FarmBaseMapVersionId;
        FarmBaseMapVersionId = snapshot.FarmBaseMapVersionId;
        FarmBoundaryVersionId ??= snapshot.FarmBoundaryVersionId;
        VerifiedPoleCountSnapshotId = snapshot.Id;
        VerifiedBillablePoleCount = snapshot.VerifiedBillablePoleCount;
        CountVerifiedBy = snapshot.VerifiedBy;
        CountVerifiedAt = snapshot.VerifiedAt;

        if (Scope == ContractScope.V3)
        {
            UpdatedAt = snapshot.VerifiedAt;
            Version++;
            return;
        }

        var targetStatus = IsPostFlightPlantHealthOrder && RequiresBaselineMapping
            ? SurveyOrderStatus.AwaitingPaidAppointment
            : SurveyOrderStatus.AwaitingPricing;

        EnsureTransitionTo(targetStatus, snapshot.VerifiedAt);
        ApplyTransition(targetStatus, snapshot.VerifiedAt);
    }

    public void RecordFollowUpMapSnapshot(
        SurveyOrderPoleCountSnapshot snapshot,
        Guid pinnedBaselineMapVersionId,
        uint expectedVersion)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        DomainGuard.NotEmpty(pinnedBaselineMapVersionId, nameof(pinnedBaselineMapVersionId));
        DomainGuard.Utc(snapshot.VerifiedAt, nameof(snapshot.VerifiedAt));
        SurveyTransitionGuard.EnsureTimestamp(snapshot.VerifiedAt, UpdatedAt);

        if (Version != expectedVersion)
        {
            throw new InvalidOperationException(
                $"Optimistic concurrency violation: order version is {Version}, expected {expectedVersion}.");
        }

        if (RequiresBaselineMapping)
        {
            throw new InvalidOperationException("Follow-up map snapshot is only valid for follow-up orders.");
        }

        if (Status != SurveyOrderStatus.Processing)
        {
            throw new InvalidOperationException($"Cannot record follow-up map snapshot in status '{Status}'. Must be Processing.");
        }

        if (snapshot.RevisionNumber != 1)
        {
            throw new InvalidOperationException("Follow-up map snapshot must have revision number 1.");
        }

        if (VerifiedPoleCountSnapshotId.HasValue)
        {
            throw new InvalidOperationException("Follow-up pole count snapshot has already been recorded for this survey order.");
        }

        if (snapshot.SurveyOrderId != Id)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this survey order.");
        }

        if (snapshot.TenantId != TenantId)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this tenant.");
        }

        if (snapshot.FarmId != FarmId)
        {
            throw new InvalidOperationException("Pole count snapshot does not belong to this farm.");
        }

        if (FarmBoundaryVersionId.HasValue && snapshot.FarmBoundaryVersionId != FarmBoundaryVersionId.Value)
        {
            throw new InvalidOperationException("Pole count snapshot boundary version does not match survey order boundary version.");
        }

        if (!BaselineMapVersionId.HasValue || BaselineMapVersionId.Value != pinnedBaselineMapVersionId)
        {
            throw new InvalidOperationException("Survey order must have BaselineMapVersionId already pinned and matching the pinned baseline map version.");
        }

        FarmBaseMapVersionId = snapshot.FarmBaseMapVersionId;
        FarmBoundaryVersionId ??= snapshot.FarmBoundaryVersionId;
        VerifiedPoleCountSnapshotId = snapshot.Id;
        VerifiedBillablePoleCount = snapshot.VerifiedBillablePoleCount;
        CountVerifiedBy = snapshot.VerifiedBy;
        CountVerifiedAt = snapshot.VerifiedAt;
        UpdatedAt = snapshot.VerifiedAt;
        Version++;
    }

    public void SetBaselineMapVersion(
        Guid baselineMapVersionId,
        uint expectedVersion,
        DateTimeOffset occurredAt)
    {
        DomainGuard.NotEmpty(baselineMapVersionId, nameof(baselineMapVersionId));
        DomainGuard.Utc(occurredAt, nameof(occurredAt));
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);

        if (Version != expectedVersion)
        {
            throw new InvalidOperationException(
                $"Optimistic concurrency violation: order version is {Version}, expected {expectedVersion}.");
        }

        BaselineMapVersionId = baselineMapVersionId;
        UpdatedAt = occurredAt;
        Version++;
    }

    public void PinFollowUpFarmBoundary(
        Guid farmBoundaryVersionId,
        Guid confirmedBy,
        DateTimeOffset occurredAt)
    {
        EnsureV3Scope();
        if (RequiresBaselineMapping)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "Only follow-up orders can pin an existing approved farm boundary.");
        }

        DomainGuard.NotEmpty(farmBoundaryVersionId, nameof(farmBoundaryVersionId));
        DomainGuard.NotEmpty(confirmedBy, nameof(confirmedBy));
        DomainGuard.Utc(occurredAt, nameof(occurredAt));
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);

        if (FarmBoundaryVersionId.HasValue && FarmBoundaryVersionId.Value != farmBoundaryVersionId)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "Follow-up order already has a different pinned farm boundary.");
        }

        FarmBoundaryVersionId = farmBoundaryVersionId;
        ScopeConfirmedBy ??= confirmedBy;
        ScopeConfirmedAt ??= occurredAt;
        UpdatedAt = occurredAt;
        Version++;
    }

    public Result RecordInternalApprovedResult(
        SurveyInternalApprovedResultRevision resultRevision,
        SurveyInternalApprovedResultRevision? currentRevision,
        SurveyOrderPoleCountSnapshot countSnapshot,
        uint expectedVersion)
    {
        if (resultRevision is null)
            return Result.Failure(AppError.Validation("ResultRevision.Required", "Internal approved result revision is required."));

        if (countSnapshot is null)
            return Result.Failure(AppError.Validation("CountSnapshot.Required", "Pole count snapshot is required."));

        if (Scope != ContractScope.V3)
            return Result.Failure(AppError.Validation("SurveyOrder.ScopeInvalid", "Only V3 orders can record internal approved result revisions."));

        if (resultRevision.ReviewedAt == default || resultRevision.ReviewedAt.Offset != TimeSpan.Zero)
            return Result.Failure(AppError.Validation("ReviewedAt.Invalid", "ReviewedAt must be a valid UTC timestamp."));

        if (resultRevision.ReviewedAt < UpdatedAt)
            return Result.Failure(AppError.Validation("ReviewedAt.BeforeUpdatedAt", "ReviewedAt cannot be earlier than order last updated timestamp."));

        if (Version != expectedVersion)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.ConcurrencyViolation",
                $"Optimistic concurrency violation: order version is {Version}, expected {expectedVersion}."));
        }

        if (Status != SurveyOrderStatus.Processing && Status != SurveyOrderStatus.AwaitingSettlement)
        {
            return Result.Failure(AppError.Validation(
                "SurveyOrder.StatusInvalid",
                $"Cannot record internal approved result in status '{Status}'. Must be Processing or AwaitingSettlement."));
        }

        if (resultRevision.SurveyOrderId != Id || resultRevision.TenantId != TenantId || resultRevision.FarmId != FarmId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.ContextMismatch",
                "Internal approved result revision does not match survey order tenant, farm, or order identifier."));
        }

        if (!resultRevision.IsCurrent)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.NotCurrent",
                "Only an active current result revision can be recorded on the order."));
        }

        // Lineage verification against actual current predecessor revision
        if (!CurrentApprovedResultRevisionId.HasValue)
        {
            if (currentRevision is not null)
            {
                return Result.Failure(AppError.Conflict(
                    "ResultRevision.LineageStateMismatch",
                    "Current approved result revision must be null when order has no active approval."));
            }

            if (resultRevision.RevisionNumber != 1)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.InitialRevisionNumberInvalid",
                    "Initial internal approved result revision must have revision number 1."));
            }

            if (resultRevision.PredecessorRevisionId.HasValue)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.InitialPredecessorInvalid",
                    "Initial internal approved result revision cannot have a predecessor."));
            }
        }
        else
        {
            if (currentRevision is null)
            {
                return Result.Failure(AppError.Conflict(
                    "ResultRevision.CurrentRevisionMissing",
                    "Current approved result revision must be provided for correction."));
            }

            if (currentRevision.Id != CurrentApprovedResultRevisionId.Value)
            {
                return Result.Failure(AppError.Conflict(
                    "ResultRevision.CurrentPointerMismatch",
                    "Provided current revision does not match the order current approved result pointer."));
            }

            if (currentRevision.SurveyOrderId != Id || currentRevision.TenantId != TenantId || currentRevision.FarmId != FarmId)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.CurrentRevisionContextMismatch",
                    "Current revision context does not match survey order tenant, farm, or order identifier."));
            }

            if (currentRevision.RevisionNumber == int.MaxValue)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.RevisionLimitReached",
                    "Revision sequence has reached maximum integer limit."));
            }

            if (resultRevision.Id == currentRevision.Id)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.SelfReference",
                    "New revision cannot have the same identifier as current predecessor revision."));
            }

            if (!resultRevision.PredecessorRevisionId.HasValue || resultRevision.PredecessorRevisionId.Value != currentRevision.Id)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.PredecessorMismatch",
                    "New revision predecessor must match the identifier of the current predecessor revision."));
            }

            if (resultRevision.RevisionNumber != currentRevision.RevisionNumber + 1)
            {
                return Result.Failure(AppError.Validation(
                    "ResultRevision.RevisionSequenceInvalid",
                    $"New revision number must be exactly {currentRevision.RevisionNumber + 1}."));
            }

            // If predecessor has already been superseded, its successor pointer must match new revision ID
            if (!currentRevision.IsCurrent || currentRevision.SuccessorRevisionId.HasValue)
            {
                if (!currentRevision.SuccessorRevisionId.HasValue || currentRevision.SuccessorRevisionId.Value != resultRevision.Id)
                {
                    return Result.Failure(AppError.Conflict(
                        "ResultRevision.PredecessorAlreadySuperseded",
                        "Predecessor revision has already been superseded by a different successor revision."));
                }
            }
        }

        // Verification against loaded count snapshot
        if (countSnapshot.Id != resultRevision.PoleCountSnapshotId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.SnapshotIdMismatch",
                "Result revision pole count snapshot identifier does not match provided snapshot."));
        }

        if (countSnapshot.SurveyOrderId != Id || countSnapshot.TenantId != TenantId || countSnapshot.FarmId != FarmId)
        {
            return Result.Failure(AppError.Validation(
                "CountSnapshot.ContextMismatch",
                "Pole count snapshot context does not match survey order tenant, farm, or order identifier."));
        }

        if (countSnapshot.MissionId != resultRevision.MissionId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.MissionMismatch",
                "Result revision mission identifier does not match count snapshot mission identifier."));
        }

        if (countSnapshot.CaptureAttemptId != resultRevision.CaptureAttemptId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.AttemptMismatch",
                "Result revision capture attempt identifier does not match count snapshot capture attempt identifier."));
        }

        if (countSnapshot.FarmBaseMapVersionId != resultRevision.FarmBaseMapVersionId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.BaseMapMismatch",
                "Result revision base map version does not match count snapshot base map version."));
        }

        if (countSnapshot.FarmBoundaryVersionId != resultRevision.FarmBoundaryVersionId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.BoundaryMismatch",
                "Result revision farm boundary version does not match count snapshot farm boundary version."));
        }

        if (countSnapshot.MappingCandidateBatchId != resultRevision.MappingCandidateBatchId)
        {
            return Result.Failure(AppError.Validation(
                "ResultRevision.CandidateBatchMismatch",
                "Result revision mapping candidate batch does not match count snapshot candidate batch."));
        }

        CurrentApprovedResultRevisionId = resultRevision.Id;
        VerifiedPoleCountSnapshotId = countSnapshot.Id;
        VerifiedBillablePoleCount = countSnapshot.VerifiedBillablePoleCount;
        UpdatedAt = resultRevision.ReviewedAt;
        Version++;
        return Result.Success();
    }

    public Result FinalizeInvoiceRevision(
        SurveyInvoiceRevision invoiceRevision,
        SurveyInvoiceRevision? currentInvoiceRevision,
        uint expectedVersion)
    {
        if (invoiceRevision is null)
            return Result.Failure(AppError.Validation("InvoiceRevision.Required", "Invoice revision is required."));

        if (Scope != ContractScope.V3)
            return Result.Failure(AppError.Validation("SurveyOrder.ScopeInvalid", "Only V3 orders can finalize invoice revisions."));

        if (invoiceRevision.FinalizedAt == default || invoiceRevision.FinalizedAt.Offset != TimeSpan.Zero)
            return Result.Failure(AppError.Validation("FinalizedAt.Invalid", "FinalizedAt must be a valid UTC timestamp."));

        if (invoiceRevision.FinalizedAt < UpdatedAt)
            return Result.Failure(AppError.Validation("FinalizedAt.BeforeUpdatedAt", "FinalizedAt cannot be earlier than order last updated timestamp."));

        if (Version != expectedVersion)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.ConcurrencyViolation",
                $"Optimistic concurrency violation: order version is {Version}, expected {expectedVersion}."));
        }

        if (!CurrentApprovedResultRevisionId.HasValue)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.ApprovalRequired",
                "Cannot finalize invoice revision without an active internal approved result."));
        }

        if (invoiceRevision.ApprovedResultRevisionId != CurrentApprovedResultRevisionId.Value)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.ApprovalMismatch",
                "Invoice revision does not reference the current approved internal result."));
        }

        if (invoiceRevision.SurveyOrderId != Id || invoiceRevision.TenantId != TenantId || invoiceRevision.FarmId != FarmId)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.ContextMismatch",
                "Invoice revision does not match survey order tenant, farm, or order identifier."));
        }

        if (invoiceRevision.Status != SurveyInvoiceRevision.StatusCurrent)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.NotCurrent",
                "Only an active current invoice revision can be finalized on the order."));
        }

        // Lineage verification with actual current predecessor invoice revision
        if (!CurrentInvoiceRevisionId.HasValue)
        {
            if (currentInvoiceRevision is not null)
            {
                return Result.Failure(AppError.Conflict(
                    "InvoiceRevision.LineageStateMismatch",
                    "Current invoice revision must be null when order has no active invoice."));
            }

            if (invoiceRevision.RevisionNumber != 1)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.InitialRevisionNumberInvalid",
                    "Initial invoice revision must have revision number 1."));
            }

            if (invoiceRevision.PredecessorRevisionId.HasValue)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.InitialPredecessorInvalid",
                    "Initial invoice revision cannot have a predecessor."));
            }
        }
        else
        {
            if (currentInvoiceRevision is null)
            {
                return Result.Failure(AppError.Conflict(
                    "InvoiceRevision.CurrentRevisionMissing",
                    "Current invoice revision must be provided for correction."));
            }

            if (currentInvoiceRevision.Id != CurrentInvoiceRevisionId.Value)
            {
                return Result.Failure(AppError.Conflict(
                    "InvoiceRevision.CurrentPointerMismatch",
                    "Provided current invoice revision does not match the order current invoice pointer."));
            }

            if (currentInvoiceRevision.SurveyOrderId != Id || currentInvoiceRevision.TenantId != TenantId || currentInvoiceRevision.FarmId != FarmId)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.CurrentRevisionContextMismatch",
                    "Current invoice revision context does not match survey order tenant, farm, or order identifier."));
            }

            if (currentInvoiceRevision.RevisionNumber == int.MaxValue)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.RevisionLimitReached",
                    "Invoice revision sequence has reached maximum integer limit."));
            }

            if (invoiceRevision.Id == currentInvoiceRevision.Id)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.SelfReference",
                    "New invoice revision cannot have the same identifier as current predecessor revision."));
            }

            if (!invoiceRevision.PredecessorRevisionId.HasValue || invoiceRevision.PredecessorRevisionId.Value != currentInvoiceRevision.Id)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.PredecessorMismatch",
                    "New invoice revision predecessor must match the identifier of the current predecessor revision."));
            }

            if (invoiceRevision.RevisionNumber != currentInvoiceRevision.RevisionNumber + 1)
            {
                return Result.Failure(AppError.Validation(
                    "InvoiceRevision.RevisionSequenceInvalid",
                    $"New invoice revision number must be exactly {currentInvoiceRevision.RevisionNumber + 1}."));
            }

            // If predecessor invoice revision has already been superseded, its successor pointer must match new revision ID
            if (currentInvoiceRevision.Status == SurveyInvoiceRevision.StatusSuperseded || currentInvoiceRevision.SuccessorRevisionId.HasValue)
            {
                if (!currentInvoiceRevision.SuccessorRevisionId.HasValue || currentInvoiceRevision.SuccessorRevisionId.Value != invoiceRevision.Id)
                {
                    return Result.Failure(AppError.Conflict(
                        "InvoiceRevision.PredecessorAlreadySuperseded",
                        "Predecessor invoice revision has already been superseded by a different successor revision."));
                }
            }
        }

        // Pinned commercial terms completeness and exact match
        if (!BusinessPolicyVersionId.HasValue)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.CommercialPolicyMissing",
                "Survey order lacks pinned commercial policy version."));
        }

        if (invoiceRevision.CommercialPolicyVersionId != BusinessPolicyVersionId.Value)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.CommercialPolicyMismatch",
                "Invoice revision policy version does not match survey order pinned commercial policy version."));
        }

        if (!SurveyServicePriceId.HasValue)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.ServicePriceMissing",
                "Survey order lacks pinned survey service price identifier."));
        }

        if (invoiceRevision.SurveyServicePriceId != SurveyServicePriceId.Value)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.ServicePriceMismatch",
                "Invoice revision service price identifier does not match survey order pinned price identifier."));
        }

        if (!PricePerPoleSnapshot.HasValue)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.PricePerPoleMissing",
                "Survey order lacks pinned price per pole snapshot."));
        }

        if (invoiceRevision.PricePerPole != PricePerPoleSnapshot.Value.Amount)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.PricePerPoleMismatch",
                "Invoice revision unit price does not match pinned price per pole snapshot."));
        }

        if (string.IsNullOrWhiteSpace(Currency))
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.CurrencyMissing",
                "Survey order lacks currency configuration."));
        }

        if (!string.Equals(invoiceRevision.Currency, Currency, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.CurrencyMismatch",
                "Invoice revision currency does not match survey order currency."));
        }

        if (!VerifiedPoleCountSnapshotId.HasValue)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.CountSnapshotMissing",
                "Survey order lacks verified pole count snapshot linkage."));
        }

        if (invoiceRevision.PoleCountSnapshotId != VerifiedPoleCountSnapshotId.Value)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.CountSnapshotMismatch",
                "Invoice revision pole count snapshot does not match verified count snapshot."));
        }

        if (!VerifiedBillablePoleCount.HasValue)
        {
            return Result.Failure(AppError.Conflict(
                "SurveyOrder.VerifiedPoleCountMissing",
                "Survey order lacks verified billable pole count."));
        }

        if (invoiceRevision.VerifiedBillablePoleCount != VerifiedBillablePoleCount.Value)
        {
            return Result.Failure(AppError.Validation(
                "InvoiceRevision.VerifiedPoleCountMismatch",
                $"Invoice verified billable pole count ({invoiceRevision.VerifiedBillablePoleCount}) does not match order verified count ({VerifiedBillablePoleCount.Value})."));
        }

        if (Status != SurveyOrderStatus.Processing && Status != SurveyOrderStatus.AwaitingSettlement)
        {
            return Result.Failure(AppError.Validation(
                "SurveyOrder.StatusInvalid",
                $"Cannot finalize invoice revision in status '{Status}'. Must be Processing or AwaitingSettlement."));
        }

        EnsureCurrentOrTransitionTo(SurveyOrderStatus.AwaitingSettlement, invoiceRevision.FinalizedAt);

        CurrentInvoiceRevisionId = invoiceRevision.Id;
        FinalPrice = invoiceRevision.TotalAmount;
        RemainingAmount = invoiceRevision.DueAmount;
        VerifiedBillablePoleCount = invoiceRevision.VerifiedBillablePoleCount;

        ApplyCurrentOrTransition(SurveyOrderStatus.AwaitingSettlement, invoiceRevision.FinalizedAt);
        return Result.Success();
    }

    public void MarkBaselineAppointmentConfirmed(DateTimeOffset occurredAt)
    {
        var targetStatus = DepositPaymentStatus == SurveyPaymentStatus.Paid
            ? SurveyOrderStatus.BaselineReady
            : SurveyOrderStatus.AwaitingBaselineDeposit;

        TransitionTo(targetStatus, occurredAt);
    }

    public void RecordBaselineDepositConfirmed(
        Guid paymentId,
        decimal amount,
        DateTimeOffset confirmedAt)
    {
        DomainGuard.NotEmpty(paymentId);
        DomainGuard.Utc(confirmedAt);
        SurveyTransitionGuard.EnsureTimestamp(confirmedAt, UpdatedAt);

        if (!RequiresBaselineMapping || !CanAcceptDepositPayment())
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Order in state '{Status}' cannot confirm baseline deposit.");
        }

        if (amount != DepositAmount)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Deposit amount must be {DepositAmount} VND.");
        }

        DepositPaymentId = paymentId;
        DepositPaymentStatus = SurveyPaymentStatus.Paid;
        DepositConfirmedAt = confirmedAt;
        if (Status == SurveyOrderStatus.AwaitingBaselineDeposit)
        {
            TransitionTo(SurveyOrderStatus.BaselineReady, confirmedAt);
        }
        else
        {
            if (FinalPrice.HasValue)
                RemainingAmount = Math.Max(0m, FinalPrice.Value - DepositAmount);
            UpdatedAt = confirmedAt;
            Version++;
        }
    }

    public void RecordFollowUpDepositConfirmed(
        Guid paymentId,
        decimal amount,
        DateTimeOffset confirmedAt)
    {
        DomainGuard.NotEmpty(paymentId);
        DomainGuard.Utc(confirmedAt);
        SurveyTransitionGuard.EnsureTimestamp(confirmedAt, UpdatedAt);

        if (RequiresBaselineMapping)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "Order requires baseline mapping. Use RecordBaselineDepositConfirmed instead.");
        }

        if (!CanAcceptDepositPayment())
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "Deposit is already paid.");
        }

        if (amount != DepositAmount)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Deposit amount must be {DepositAmount} VND.");
        }

        DepositPaymentId = paymentId;
        DepositPaymentStatus = SurveyPaymentStatus.Paid;
        DepositConfirmedAt = confirmedAt;

        if (FinalPrice.HasValue)
        {
            RemainingAmount = Math.Max(0m, FinalPrice.Value - DepositAmount);
        }

        if (PostFlightSettlement && Status == SurveyOrderStatus.AwaitingBaselineDeposit)
        {
            ApplyPostFlightTransition(SurveyOrderStatus.AwaitingBaselineDeposit, SurveyOrderStatus.ReadyForPaidService, confirmedAt);
            return;
        }

        UpdatedAt = confirmedAt;
        Version++;
    }

    public void MarkBaselineReady(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.BaselineReady, occurredAt);

    public void ReopenBaselineAppointment(DateTimeOffset occurredAt)
    {
        TransitionTo(SurveyOrderStatus.AwaitingBaselineAppointment, occurredAt);
        BoundaryCaptureSessionId = null;
        BaselineRoutePlanId = null;
    }

    public void RecordBoundaryCapture(
        Guid boundaryCaptureSessionId,
        Guid farmBoundaryVersionId,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        DomainGuard.NotEmpty(boundaryCaptureSessionId);
        if (!RequiresBaselineMapping ||
            (Status != SurveyOrderStatus.AwaitingBoundaryCapture &&
             Status != SurveyOrderStatus.AwaitingBaselineDeposit))
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "Boundary capture is only valid for an unmapped order awaiting field capture.");
        }

        ValidateBoundaryAndScope(farmBoundaryVersionId, verifiedBy, verifiedAt);
        SurveyTransitionGuard.EnsureTimestamp(verifiedAt, UpdatedAt);
        BoundaryCaptureSessionId = boundaryCaptureSessionId;
        BaselineRoutePlanId = null;
        FarmBoundaryVersionId = farmBoundaryVersionId;
        ScopeConfirmedBy = verifiedBy;
        ScopeConfirmedAt = verifiedAt;
        UpdatedAt = verifiedAt;
        Version++;
    }

    public void ApproveBaselineRoute(
        Guid baselineRoutePlanId,
        Guid boundaryCaptureSessionId,
        Guid farmBoundaryVersionId,
        DateTimeOffset approvedAt)
    {
        DomainGuard.NotEmpty(baselineRoutePlanId);
        DomainGuard.NotEmpty(boundaryCaptureSessionId);
        DomainGuard.NotEmpty(farmBoundaryVersionId);

        if (BoundaryCaptureSessionId != boundaryCaptureSessionId ||
            FarmBoundaryVersionId != farmBoundaryVersionId)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "The route plan does not match the current capture session and boundary version.");
        }

        EnsureTransitionTo(SurveyOrderStatus.BaselineReady, approvedAt);
        BaselineRoutePlanId = baselineRoutePlanId;
        ApplyTransition(SurveyOrderStatus.BaselineReady, approvedAt);
    }

    public void StartBaselineMapping(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.BaselineInProgress, occurredAt);

    public void MarkBaselineCandidatesReady(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.AwaitingBaselineReview, occurredAt);

    private bool IsPostFlightPlantHealthOrder =>
        Scope == ContractScope.Legacy && PostFlightSettlement &&
        BookedServiceType == SurveyServiceType.PlantHealth;

    internal bool CanManagerSchedulePlantHealth =>
        IsPostFlightPlantHealthOrder && FarmBaseMapVersionId.HasValue &&
        ServiceReviewedAt is null;

    public void RecordBaselinePublication(
        Guid farmBaseMapVersionId,
        ConfirmedSurveyPoleCount confirmedPoleCount,
        Guid confirmedBy,
        DateTimeOffset confirmedAt,
        Guid? farmBoundaryVersionId = null)
    {
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(confirmedBy);
        var validatedPoleCount =
            global::AgriDrone.Modules.Surveys.Domain.ConfirmedSurveyPoleCount
                .Create(confirmedPoleCount.Value);
        EnsureTransitionTo(SurveyOrderStatus.AwaitingPricing, confirmedAt);

        if (farmBoundaryVersionId.HasValue && farmBoundaryVersionId.Value != Guid.Empty)
        {
            FarmBoundaryVersionId = farmBoundaryVersionId.Value;
        }

        if (FarmBoundaryVersionId is null || FarmBoundaryVersionId == Guid.Empty)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Farm boundary version ID is required when recording baseline publication.");
        }

        if (ScopeConfirmedBy is null)
        {
            ScopeConfirmedBy = confirmedBy;
            ScopeConfirmedAt = confirmedAt;
        }

        FarmBaseMapVersionId = farmBaseMapVersionId;
        ConfirmedSurveyPoleCount = validatedPoleCount;
        PoleCountSource = SurveyPoleCountSource.BaselinePublication;
        PoleCountEvidenceReference = null;
        PoleCountConfirmedBy = confirmedBy;
        PoleCountConfirmedAt = confirmedAt;
        ApplyTransition(
            IsPostFlightPlantHealthOrder && RequiresBaselineMapping
                ? SurveyOrderStatus.AwaitingPaidAppointment
                : SurveyOrderStatus.AwaitingPricing,
            confirmedAt);
    }

    public void ConfirmPricing(
        Guid surveyServicePriceId,
        PricePerPole pricePerPole,
        CurrencyCode currency,
        Guid confirmedBy,
        DateTimeOffset confirmedAt)
    {
        DomainGuard.NotEmpty(surveyServicePriceId);
        DomainGuard.NotEmpty(confirmedBy);
        EnsurePricingAllowed(confirmedAt);
        if (UsesComponentPricing)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Component-priced Combo requires independently verified mapping and Health counts through pole-count confirmation.");

        if (currency != CurrencyCode.Vnd)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Only VND per-pole pricing is supported in the MVP.");
        }

        if (FarmBoundaryVersionId is null ||
            FarmBaseMapVersionId is null ||
            ConfirmedSurveyPoleCount is null)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Boundary, base-map and confirmed pole-count snapshots are required before pricing.");
        }

        var validatedPrice = global::AgriDrone.Modules.Surveys.Domain.PricePerPole
            .Create(PostFlightSettlement ? BookedPricePerPole!.Value : pricePerPole.Amount);

        var originalPrice = Money.CalculateSurveyPrice(
            ConfirmedSurveyPoleCount.Value, validatedPrice, currency);
        var effectivePrice = PostFlightSettlement ? GetEffectivePricePerPole(validatedPrice) : validatedPrice;
        var finalPrice = Money.CalculateSurveyPrice(
            ConfirmedSurveyPoleCount.Value, effectivePrice, currency);

        SurveyServicePriceId = PostFlightSettlement ? BookedServicePriceId : surveyServicePriceId;
        PricePerPoleSnapshot = effectivePrice;
        Currency = currency.Value;
        FinalPrice = finalPrice.Amount;
        var depositCredit = DepositPaymentStatus == SurveyPaymentStatus.Paid
            ? DepositAmount
            : 0m;
        RemainingAmount = Math.Max(0m, finalPrice.Amount - depositCredit);
        CaptureOriginalCommercialSnapshot(
            PostFlightSettlement ? BookedServicePriceId!.Value : surveyServicePriceId,
            ConfirmedSurveyPoleCount.Value,
            validatedPrice,
            originalPrice.Amount);
        PricingConfirmedBy = confirmedBy;
        PricingConfirmedAt = confirmedAt;
        ApplyTransition(PostFlightSettlement ? SurveyOrderStatus.AwaitingPayment : SurveyOrderStatus.AwaitingPaidAppointment, confirmedAt);
    }

    public void ConfirmPoleCountAndPricing(
        Guid farmBaseMapVersionId,
        ConfirmedSurveyPoleCount confirmedPoleCount,
        SurveyPoleCountSource poleCountSource,
        string evidenceReference,
        Guid surveyServicePriceId,
        PricePerPole pricePerPole,
        CurrencyCode currency,
        Guid confirmedBy,
        DateTimeOffset confirmedAt)
    {
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(surveyServicePriceId);
        DomainGuard.NotEmpty(confirmedBy);
        DomainGuard.Utc(confirmedAt);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceReference);

        var normalizedEvidence = evidenceReference.Trim();
        if (normalizedEvidence.Length > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(evidenceReference),
                "Pole-count evidence reference cannot exceed 1000 characters.");
        }

        if (!Enum.IsDefined(poleCountSource))
        {
            throw new ArgumentOutOfRangeException(nameof(poleCountSource));
        }

        EnsurePricingAllowed(confirmedAt);
        if (UsesComponentPricing)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Use the component confirmation with both verified counts.");

        if (currency != CurrencyCode.Vnd)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Only VND per-pole pricing is supported in the MVP.");
        }

        if (FarmBoundaryVersionId is null || ScopeConfirmedBy is null)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "An approved boundary and verified scope are required before pricing.");
        }

        var validatedPoleCount =
            global::AgriDrone.Modules.Surveys.Domain.ConfirmedSurveyPoleCount
                .Create(confirmedPoleCount.Value);
        var validatedPrice = global::AgriDrone.Modules.Surveys.Domain.PricePerPole
            .Create(PostFlightSettlement ? BookedPricePerPole!.Value : pricePerPole.Amount);
        var originalPrice = Money.CalculateSurveyPrice(
            validatedPoleCount,
            validatedPrice,
            currency);

        var effectivePricePerPole = GetEffectivePricePerPole(validatedPrice);
        var finalPriceAmount = Money.CalculateSurveyPrice(
            validatedPoleCount, effectivePricePerPole, currency).Amount;

        FarmBaseMapVersionId = farmBaseMapVersionId;
        ConfirmedSurveyPoleCount = validatedPoleCount;
        PoleCountSource = poleCountSource;
        PoleCountEvidenceReference = normalizedEvidence;
        PoleCountConfirmedBy = confirmedBy;
        PoleCountConfirmedAt = confirmedAt;
        SurveyServicePriceId = PostFlightSettlement ? BookedServicePriceId : surveyServicePriceId;
        PricePerPoleSnapshot = effectivePricePerPole;
        Currency = currency.Value;
        FinalPrice = finalPriceAmount;
        var depositCredit = DepositPaymentStatus == SurveyPaymentStatus.Paid
            ? DepositAmount
            : 0m;
        RemainingAmount = Math.Max(0m, finalPriceAmount - depositCredit);
        CaptureOriginalCommercialSnapshot(
            PostFlightSettlement ? BookedServicePriceId!.Value : surveyServicePriceId,
            validatedPoleCount,
            validatedPrice,
            originalPrice.Amount);
        PricingConfirmedBy = confirmedBy;
        PricingConfirmedAt = confirmedAt;
        ApplyTransition(PostFlightSettlement ? SurveyOrderStatus.AwaitingPayment : SurveyOrderStatus.AwaitingPaidAppointment, confirmedAt);
    }

    public void ConfirmComboComponentPricing(Guid farmBaseMapVersionId, int mappingPoleCount, int plantHealthPoleCount,
        SurveyPoleCountSource poleCountSource, string evidenceReference, Guid confirmedBy, DateTimeOffset confirmedAt)
    {
        EnsurePricingAllowed(confirmedAt);
        if (!UsesComponentPricing || Scope != ContractScope.Legacy || !PostFlightSettlement ||
            BookedServiceType != SurveyServiceType.PlantHealth)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "The Order has no booked Combo component rates.");
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(confirmedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceReference);
        if (evidenceReference.Trim().Length > 1000 || !Enum.IsDefined(poleCountSource) ||
            FarmBoundaryVersionId is null || ScopeConfirmedBy is null || mappingPoleCount <= 0 ||
            plantHealthPoleCount <= 0 || plantHealthPoleCount > mappingPoleCount)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Verified mapping/Health counts, approved scope and evidence are required; Health must be within the map.");
        var percentage = ComboDiscountPercentage ?? 0m;
        if (percentage < 0m || percentage >= 100m)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete, "Invalid saved Combo discount.");
        var mapSubtotal = mappingPoleCount * BookedMappingPricePerPole!.Value;
        var healthSubtotal = plantHealthPoleCount * BookedPlantHealthPricePerPole!.Value;
        var gross = mapSubtotal + healthSubtotal;
        var total = decimal.Round(gross * (1m - percentage / 100m), 0, MidpointRounding.AwayFromZero);
        if (gross > 9_999_999_999_999_999.99m || total <= 0m || total > 9_999_999_999_999_999.99m)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete, "Final Combo total is outside the supported VND range.");

        FarmBaseMapVersionId = farmBaseMapVersionId;
        ConfirmedMappingPoleCount = mappingPoleCount;
        ConfirmedPlantHealthPoleCount = plantHealthPoleCount;
        MappingSubtotal = mapSubtotal;
        PlantHealthSubtotal = healthSubtotal;
        ComboDiscountAmount = gross - total;
        ConfirmedSurveyPoleCount = global::AgriDrone.Modules.Surveys.Domain.ConfirmedSurveyPoleCount.Create(plantHealthPoleCount);
        SurveyServicePriceId = BookedServicePriceId;
        // Nominal combined rate is kept for compatibility; V2/API component fields define the invoice.
        PricePerPoleSnapshot = PricePerPole.Create(BookedPricePerPole!.Value);
        Currency = "VND";
        FinalPrice = total;
        RemainingAmount = Math.Max(0m, total - DepositAmount);
        PoleCountSource = poleCountSource;
        PoleCountEvidenceReference = evidenceReference.Trim();
        ScopeConfirmedBy ??= confirmedBy;
        PoleCountConfirmedBy = confirmedBy;
        PoleCountConfirmedAt = confirmedAt;
        PricingConfirmedBy = confirmedBy;
        PricingConfirmedAt = confirmedAt;
        CaptureOriginalCommercialSnapshot(BookedServicePriceId!.Value,
            ConfirmedSurveyPoleCount.Value, PricePerPoleSnapshot.Value, gross);
        ApplyTransition(SurveyOrderStatus.AwaitingPayment, confirmedAt);
    }

    private void EnsurePricingAllowed(DateTimeOffset confirmedAt)
    {
        if (Scope != ContractScope.Legacy)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                "V3 orders use their pinned commercial snapshot and V3 invoice finalization.");
        }

        if (!PostFlightSettlement)
        {
            EnsureTransitionTo(SurveyOrderStatus.AwaitingPaidAppointment, confirmedAt);
            return;
        }
        SurveyTransitionGuard.EnsureTimestamp(confirmedAt, UpdatedAt);
        if (Status != SurveyOrderStatus.AwaitingPricing || ServiceReviewedAt is null ||
            BookedServicePriceId is null || BookedPricePerPole is null ||
            DepositPaymentStatus != SurveyPaymentStatus.Paid)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition,
                "Final pricing requires post-flight Manager-reviewed results, frozen booking terms and a paid deposit.");
    }

    public void MarkPaidAppointmentConfirmed(DateTimeOffset occurredAt)
    {
        if (PostFlightSettlement)
        {
            if (ServiceReviewedAt is not null)
                throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition, "The survey has already been reviewed.");
            var target = DepositPaymentStatus == SurveyPaymentStatus.Paid
                ? SurveyOrderStatus.ReadyForPaidService : SurveyOrderStatus.AwaitingBaselineDeposit;
            ApplyPostFlightTransition(Status == SurveyOrderStatus.AwaitingPricing
                ? SurveyOrderStatus.AwaitingPricing : SurveyOrderStatus.AwaitingPaidAppointment, target, occurredAt);
        }
        else TransitionTo(SurveyOrderStatus.AwaitingPayment, occurredAt);
    }

    public void ReopenPaidAppointment(DateTimeOffset occurredAt)
    {
        if (PostFlightSettlement)
        {
            if (ServiceReviewedAt is not null || Status is not (SurveyOrderStatus.ReadyForPaidService or SurveyOrderStatus.AwaitingBaselineDeposit))
                throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition, "Only an unflown service appointment can be reopened.");
            ApplyPostFlightTransition(Status, SurveyOrderStatus.AwaitingPaidAppointment, occurredAt);
        }
        else TransitionTo(SurveyOrderStatus.AwaitingPaidAppointment, occurredAt);
    }

    public void MarkPaymentConfirmed(DateTimeOffset occurredAt)
    {
        if (Scope == ContractScope.V3)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition,
                "V3 settlement requires the reviewed-result release coordinator.");
        if (PostFlightSettlement)
        {
            if (ServiceReviewedAt is null || FinalPrice is not > 0m ||
                ConfirmedSurveyPoleCount is null || PricePerPoleSnapshot is null ||
                RemainingAmount is null or < 0m || DepositPaymentStatus != SurveyPaymentStatus.Paid)
                throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition,
                    "Reviewed post-flight results, a finalized invoice and a paid deposit are required before settlement.");
            ApplyPostFlightTransition(SurveyOrderStatus.AwaitingPayment, SurveyOrderStatus.Completed, occurredAt);
        }
        else TransitionTo(SurveyOrderStatus.ReadyForPaidService, occurredAt);
    }

    public bool CanAcceptDepositPayment() => DepositAmount > 0m &&
        DepositPaymentStatus != SurveyPaymentStatus.Paid &&
        (PostFlightSettlement
            ? (Status is SurveyOrderStatus.AwaitingBaselineDeposit or SurveyOrderStatus.PendingBoundaryVerification
                or SurveyOrderStatus.AwaitingPaidAppointment or SurveyOrderStatus.AwaitingBaselineAppointment ||
                (Status == SurveyOrderStatus.AwaitingPayment && DepositPaymentStatus == SurveyPaymentStatus.Refunded))
            : RequiresBaselineMapping
            ? Status == SurveyOrderStatus.AwaitingBaselineDeposit ||
              (DepositPaymentStatus == SurveyPaymentStatus.Refunded &&
               Status is SurveyOrderStatus.AwaitingPricing or SurveyOrderStatus.AwaitingPaidAppointment
                   or SurveyOrderStatus.AwaitingPayment)
            : Status is SurveyOrderStatus.PendingBoundaryVerification or SurveyOrderStatus.AwaitingPricing
                or SurveyOrderStatus.AwaitingPaidAppointment or SurveyOrderStatus.AwaitingPayment);

    public bool IsZeroBalanceSettled() =>
        FinalPrice is > 0 && RemainingAmount == 0m &&
        DepositPaymentStatus == SurveyPaymentStatus.Paid &&
        Status is SurveyOrderStatus.ReadyForPaidService or SurveyOrderStatus.InProgress
            or SurveyOrderStatus.PendingReview or SurveyOrderStatus.Completed;

    public PricePerPole GetEffectivePricePerPole(PricePerPole cataloguePrice)
    {
        var bookingPrice = PostFlightSettlement ? BookedPricePerPole!.Value : cataloguePrice.Amount;
        var percentage = ComboDiscountPercentage ?? 0m;
        if (percentage < 0m || percentage >= 100m)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "The saved Combo discount must be at least 0 and less than 100.");
        // Checkout accepts whole VND; preserve the positive per-pole invariant.
        var amount = decimal.Round(bookingPrice * (1m - percentage / 100m),
            0, MidpointRounding.AwayFromZero);
        return PricePerPole.Create(Math.Max(1m, amount));
    }

    public void RevokePaidServiceReadiness(DateTimeOffset occurredAt)
    {
        if (PostFlightSettlement && Status == SurveyOrderStatus.Completed)
            ApplyPostFlightTransition(SurveyOrderStatus.Completed, SurveyOrderStatus.AwaitingPayment, occurredAt);
        else if (Status == SurveyOrderStatus.ReadyForPaidService)
            TransitionTo(SurveyOrderStatus.AwaitingPayment, occurredAt);
    }

    public void RevokeBaselineDeposit(DateTimeOffset occurredAt)
    {
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);
        DepositPaymentStatus = SurveyPaymentStatus.Refunded;
        DepositPaymentId = null;
        DepositConfirmedAt = null;

        if (Status == SurveyOrderStatus.BaselineReady)
        {
            TransitionTo(SurveyOrderStatus.AwaitingBaselineDeposit, occurredAt);
        }
        else
        {
            if (FinalPrice.HasValue)
            {
                RemainingAmount = FinalPrice.Value;
            }
            if (PostFlightSettlement && Status == SurveyOrderStatus.ReadyForPaidService)
                Status = SurveyOrderStatus.AwaitingBaselineDeposit;
            else if (Status == SurveyOrderStatus.ReadyForPaidService || (PostFlightSettlement && Status == SurveyOrderStatus.Completed))
                Status = SurveyOrderStatus.AwaitingPayment;
            UpdatedAt = occurredAt;
            Version++;
        }
    }

    public void ApplyPriceAdjustment(
        Guid surveyServicePriceId,
        ConfirmedSurveyPoleCount confirmedPoleCount,
        PricePerPole pricePerPole,
        CurrencyCode currency,
        Guid appliedBy,
        DateTimeOffset appliedAt)
    {
        DomainGuard.NotEmpty(surveyServicePriceId);
        DomainGuard.NotEmpty(appliedBy);
        DomainGuard.Utc(appliedAt);
        SurveyTransitionGuard.EnsureTimestamp(appliedAt, UpdatedAt);
        if (UsesComponentPricing)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "A single-count price adjustment cannot replace a two-component Combo invoice.");

        if (Status is not (
            SurveyOrderStatus.AwaitingPaidAppointment or
            SurveyOrderStatus.AwaitingPayment or
            SurveyOrderStatus.ReadyForPaidService))
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.InvalidTransition,
                $"Order in state '{Status}' cannot apply a price adjustment.");
        }

        if (FarmBoundaryVersionId is null || FarmBaseMapVersionId is null)
        {
            throw new SurveyDomainException(
                SurveyOrderDomainErrorCodes.PricingSnapshotIncomplete,
                "Boundary and base-map snapshots are required for a price adjustment.");
        }

        var finalPrice = Money.CalculateSurveyPrice(
            confirmedPoleCount,
            pricePerPole,
            currency);
        SurveyServicePriceId = surveyServicePriceId;
        ConfirmedSurveyPoleCount = confirmedPoleCount;
        PricePerPoleSnapshot = pricePerPole;
        Currency = currency.Value;
        FinalPrice = finalPrice.Amount;
        var depositCredit = DepositPaymentStatus == SurveyPaymentStatus.Paid
            ? DepositAmount
            : 0m;
        RemainingAmount = Math.Max(0m, finalPrice.Amount - depositCredit);
        PoleCountConfirmedBy = appliedBy;
        PoleCountConfirmedAt = appliedAt;
        PricingConfirmedBy = appliedBy;
        PricingConfirmedAt = appliedAt;
        UpdatedAt = appliedAt;

        if (Status == SurveyOrderStatus.ReadyForPaidService)
        {
            Status = SurveyOrderStatus.AwaitingPayment;
        }

        Version++;
    }

    private void CaptureOriginalCommercialSnapshot(
        Guid surveyServicePriceId,
        ConfirmedSurveyPoleCount poleCount,
        PricePerPole pricePerPole,
        decimal finalPrice)
    {
        if (OriginalFinalPrice.HasValue)
        {
            return;
        }

        OriginalSurveyServicePriceId = surveyServicePriceId;
        OriginalConfirmedPoleCount = poleCount;
        OriginalPricePerPoleSnapshot = pricePerPole;
        OriginalFinalPrice = finalPrice;
    }

    public void StartPaidService(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.InProgress, occurredAt);

    public void MarkAnalysisReady(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.PendingReview, occurredAt);

    public void Complete(DateTimeOffset occurredAt)
    {
        if (Scope == ContractScope.V3)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition,
                "V3 completion requires atomic reviewed-result release and financial settlement.");
        if (PostFlightSettlement)
            throw new SurveyDomainException(SurveyOrderDomainErrorCodes.InvalidTransition, "Post-flight orders complete through final settlement, after review.");
        TransitionTo(SurveyOrderStatus.Completed, occurredAt);
    }

    public void RecordPublishedPlantHealthComparison(Guid? previousOrderId, string policyVersion, string reason)
    {
        if (Status != SurveyOrderStatus.PendingReview || previousOrderId == Guid.Empty || previousOrderId == Id)
            throw new InvalidOperationException("Comparison must be resolved for the current pending publication.");
        var policy = NormalizeCompatibilityValue(policyVersion, 100, nameof(policyVersion));
        var decision = NormalizeCompatibilityValue(reason, 100, nameof(reason));
        if ((previousOrderId.HasValue && decision != "COMPATIBLE") || (!previousOrderId.HasValue && decision == "COMPATIBLE"))
            throw new InvalidOperationException("Comparison identity and compatibility reason must agree.");
        PreviousCompatibleOrderId = previousOrderId;
        PreviousOrderCompatibilityPolicyVersion = policy;
        PreviousOrderCompatibilityReason = decision;
    }

    public void Cancel(DateTimeOffset occurredAt) =>
        TransitionTo(SurveyOrderStatus.Cancelled, occurredAt);

    private static void ValidateBoundaryAndScope(
        Guid farmBoundaryVersionId,
        Guid verifiedBy,
        DateTimeOffset verifiedAt)
    {
        DomainGuard.NotEmpty(farmBoundaryVersionId);
        DomainGuard.NotEmpty(verifiedBy);
        DomainGuard.Utc(verifiedAt);
    }

    private void TransitionTo(SurveyOrderStatus target, DateTimeOffset occurredAt)
    {
        EnsureTransitionTo(target, occurredAt);
        ApplyTransition(target, occurredAt);
    }

    private void EnsureTransitionTo(
        SurveyOrderStatus target,
        DateTimeOffset occurredAt)
    {
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);
        SurveyTransitionGuard.EnsureAllowed(
            CanTransition(Status, target),
            Status,
            target,
            SurveyOrderDomainErrorCodes.InvalidTransition);
    }

    private void EnsureCurrentOrTransitionTo(
        SurveyOrderStatus target,
        DateTimeOffset occurredAt)
    {
        SurveyTransitionGuard.EnsureTimestamp(occurredAt, UpdatedAt);
        if (Status != target)
        {
            SurveyTransitionGuard.EnsureAllowed(
                CanTransition(Status, target),
                Status,
                target,
                SurveyOrderDomainErrorCodes.InvalidTransition);
        }
    }

    private void ApplyCurrentOrTransition(
        SurveyOrderStatus target,
        DateTimeOffset occurredAt)
    {
        if (Status == target)
        {
            UpdatedAt = occurredAt;
            Version++;
            return;
        }

        ApplyTransition(target, occurredAt);
    }

    private static string NormalizeCompatibilityValue(
        string value,
        int maximumLength,
        string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Compatibility value cannot exceed {maximumLength} characters.");
        }

        return normalized;
    }

    private void ApplyTransition(
        SurveyOrderStatus target,
        DateTimeOffset occurredAt)
    {
        Status = target;
        UpdatedAt = occurredAt;
        Version++;
    }
}
