using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Pagination;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

public interface IV3SystemAdminSurveyOrderQueries
{
    Task<PagedResult<V3SystemAdminSurveyOrderItem>> GetPageAsync(
        V3SystemAdminSurveyOrderFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken);

    Task<V3SystemAdminSurveyOrderDetail?> GetByIdAsync(
        Guid surveyOrderId,
        CancellationToken cancellationToken);
}

public sealed record V3SystemAdminSurveyOrderFilter(
    Guid? OrderId = null,
    string? OrderNumber = null,
    SurveyOrderStatus? Status = null,
    Guid? TenantId = null,
    Guid? FarmId = null,
    string? ServiceCode = null,
    DateTimeOffset? CreatedFromUtc = null,
    DateTimeOffset? CreatedToExclusiveUtc = null);

public sealed record V3SystemAdminSurveyOrderItem(
    Guid SurveyOrderId,
    string OrderNumber,
    Guid TenantId,
    string TenantName,
    Guid FarmId,
    string FarmName,
    string? FarmCode,
    string ServiceCode,
    string ServiceName,
    string? RequestKind,
    SurveyOrderStatus Status,
    uint OrderVersion,
    int FlightCount,
    int CompletedFlightCount,
    decimal? PricePerPole,
    decimal? MappingPricePerPole,
    decimal? PlantHealthPricePerPole,
    int? MappingPoleCount,
    int? PlantHealthPoleCount,
    decimal? MappingSubtotal,
    decimal? PlantHealthSubtotal,
    decimal? DepositAmount,
    string Currency,
    decimal? InvoiceTotalAmount,
    decimal PaidAmount,
    decimal? DueAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    Guid? CurrentManagerAssignmentId = null,
    SurveyOrderManagerAssignmentStatus? AssignmentStatus = null,
    int? FlightDeadlineDays = null,
    DateTimeOffset? CurrentFlightDeadlineAt = null,
    bool IsDeadlineOverdue = false,
    Guid? PricingConfigId = null,
    int? PricingConfigVersion = null,
    decimal? DistanceKm = null,
    string? DistanceSource = null,
    decimal? MinimumTripFee = null,
    decimal? TravelFee = null,
    decimal? DepositServicePart = null);

public sealed record V3SystemAdminSurveyOrderDetail(
    Guid SurveyOrderId,
    string OrderNumber,
    Guid TenantId,
    string TenantName,
    Guid FarmId,
    string FarmName,
    string? FarmCode,
    string ServiceCode,
    string ServiceName,
    string? RequestKind,
    SurveyOrderStatus Status,
    uint OrderVersion,
    int FlightCount,
    int CompletedFlightCount,
    decimal? PricePerPole,
    decimal? MappingPricePerPole,
    decimal? PlantHealthPricePerPole,
    int? MappingPoleCount,
    int? PlantHealthPoleCount,
    decimal? MappingSubtotal,
    decimal? PlantHealthSubtotal,
    decimal? DepositAmount,
    string Currency,
    decimal? InvoiceTotalAmount,
    decimal PaidAmount,
    decimal? DueAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    TenantOwnerCurrentAppointmentItem? CurrentAppointment,
    IReadOnlyList<V3OrderFlightItem> Flights,
    Guid? AssignedManagerProfileId,
    string? AssignedManagerName,
    Guid? CurrentManagerAssignmentId = null,
    SurveyOrderManagerAssignmentStatus? AssignmentStatus = null,
    DateTimeOffset? AssignedAt = null,
    DateTimeOffset? AcceptedAt = null,
    DateTimeOffset? CheckedOutAt = null,
    int? FlightDeadlineDays = null,
    DateTimeOffset? InitialFlightDeadlineAt = null,
    DateTimeOffset? CurrentFlightDeadlineAt = null,
    DateOnly? DeadlineLocalDate = null,
    string? DeadlineTimeZoneId = null,
    bool IsDeadlineOverdue = false,
    Guid? PricingConfigId = null,
    int? PricingConfigVersion = null,
    decimal? DistanceKm = null,
    string? DistanceSource = null,
    decimal? MinimumTripFee = null,
    decimal? TravelFee = null,
    decimal? DepositServicePart = null);

public sealed record CaptureAttemptFlightProjection(
    Guid CaptureAttemptId,
    Guid OrderId,
    int AttemptIndex,
    CaptureAttemptStatus Status,
    Guid? MappingSourceAttemptId,
    Guid? SupersededAttemptId,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt);

public static class V3OrderFlightRules
{
    public const string FlightTypeMap = "MAP";
    public const string FlightTypeDiseaseCapture = "DISEASE_CAPTURE";
    public const string FlightTypeReflight = "REFLIGHT";

    public static bool IsFlownStatus(CaptureAttemptStatus status) =>
        status is CaptureAttemptStatus.InFlight
            or CaptureAttemptStatus.AwaitingUpload
            or CaptureAttemptStatus.Uploaded
            or CaptureAttemptStatus.Processing
            or CaptureAttemptStatus.Accepted
            or CaptureAttemptStatus.ReflightRequired
            or CaptureAttemptStatus.FlightFailed;

    public static bool IsCompletedStatus(CaptureAttemptStatus status) =>
        status == CaptureAttemptStatus.Accepted;

    public static string ToStatusCode(CaptureAttemptStatus status) => status switch
    {
        CaptureAttemptStatus.Planned => "PLANNED",
        CaptureAttemptStatus.PreflightReady => "PREFLIGHT_READY",
        CaptureAttemptStatus.InFlight => "IN_FLIGHT",
        CaptureAttemptStatus.AwaitingUpload => "AWAITING_UPLOAD",
        CaptureAttemptStatus.Uploaded => "UPLOADED",
        CaptureAttemptStatus.Processing => "PROCESSING",
        CaptureAttemptStatus.Accepted => "ACCEPTED",
        CaptureAttemptStatus.ReflightRequired => "REFLIGHT_REQUIRED",
        CaptureAttemptStatus.FlightFailed => "FLIGHT_FAILED",
        CaptureAttemptStatus.Cancelled => "CANCELLED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported CaptureAttemptStatus.")
    };

    public static string? MapRequestKind(SurveyRequestKind? kind) => kind switch
    {
        SurveyRequestKind.ExistingFarmSurvey => "FOLLOW_UP",
        SurveyRequestKind.NewCustomer or SurveyRequestKind.ExistingTenantNewFarm => "FIRST",
        _ => null
    };

    public static IReadOnlyList<V3OrderFlightItem> MapFlights(
        IReadOnlyList<CaptureAttemptFlightProjection> attempts)
    {
        if (attempts.Count == 0)
            return [];

        var ordered = attempts
            .OrderBy(a => a.AttemptIndex)
            .ThenBy(a => a.CaptureAttemptId)
            .ToArray();

        var statusById = ordered.ToDictionary(a => a.CaptureAttemptId, a => a.Status);

        var items = new V3OrderFlightItem[ordered.Length];
        for (var i = 0; i < ordered.Length; i++)
        {
            var attempt = ordered[i];
            var baseFlightType = attempt.MappingSourceAttemptId.HasValue
                ? FlightTypeDiseaseCapture
                : FlightTypeMap;

            // Always evaluate SupersededAttemptId BEFORE MappingSourceAttemptId
            // because disease-branch reflights keep MappingSourceAttemptId.
            var isReflight = attempt.SupersededAttemptId.HasValue;
            var isFreeReflight = isReflight;
            var flightType = isReflight ? FlightTypeReflight : baseFlightType;

            string? reflightTriggerStatus = null;
            if (isReflight && statusById.TryGetValue(attempt.SupersededAttemptId!.Value, out var prevStatus))
            {
                reflightTriggerStatus = ToStatusCode(prevStatus);
            }

            items[i] = new V3OrderFlightItem(
                CaptureAttemptId: attempt.CaptureAttemptId,
                AttemptIndex: attempt.AttemptIndex,
                FlightType: flightType,
                BaseFlightType: baseFlightType,
                IsReflight: isReflight,
                IsFreeReflight: isFreeReflight,
                ReflightTriggerStatus: reflightTriggerStatus,
                Status: ToStatusCode(attempt.Status),
                StartedAt: attempt.StartedAt,
                EndedAt: attempt.EndedAt);
        }

        return items;
    }

    public static (int FlightCount, int CompletedFlightCount) CountFlights(
        IReadOnlyList<CaptureAttemptFlightProjection> attempts)
    {
        var flown = 0;
        var completed = 0;
        foreach (var attempt in attempts)
        {
            if (IsFlownStatus(attempt.Status))
                flown++;
            if (IsCompletedStatus(attempt.Status))
                completed++;
        }

        return (flown, completed);
    }

    public static string ResolveAppointmentFlightType(
        SurveyAppointmentPurpose purpose,
        IReadOnlyList<CaptureAttemptFlightProjection> attempts)
    {
        var isDiseaseBranch = purpose == SurveyAppointmentPurpose.DiseaseCapture;
        var latestInBranch = attempts
            .Where(a => a.Status != CaptureAttemptStatus.Cancelled &&
                        a.MappingSourceAttemptId.HasValue == isDiseaseBranch)
            .OrderByDescending(a => a.AttemptIndex)
            .ThenByDescending(a => a.CaptureAttemptId)
            .FirstOrDefault();

        if (latestInBranch is { SupersededAttemptId: not null })
            return FlightTypeReflight;

        return isDiseaseBranch ? FlightTypeDiseaseCapture : FlightTypeMap;
    }

    public static decimal ComputeNetPaidAmount(
        decimal confirmedReceipts,
        decimal completedRefunds,
        decimal fundingReversals) =>
        Math.Max(0m, confirmedReceipts - completedRefunds - fundingReversals);

    public static decimal ComputeEligibleNetPaid(
        Guid? currentInvoiceRevisionId,
        IReadOnlyList<V3FundingReceiptProjection> receipts,
        IReadOnlyList<V3ReconciliationDecisionProjection> decisions,
        IReadOnlyList<V3CompletedRefundProjection> completedRefunds,
        IReadOnlyList<V3UnlinkedQualityRefundProjection> unlinkedQualityRefunds,
        IReadOnlyList<V3FundingReversalProjection> reversals)
    {
        if (receipts.Count == 0)
            return 0m;

        var decisionsByReceipt = decisions
            .Where(d => d.FundingReceiptId.HasValue)
            .GroupBy(d => d.FundingReceiptId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.ReconciledAt).ThenByDescending(d => d.Id).First());

        var decisionsByPayment = decisions
            .Where(d => !d.FundingReceiptId.HasValue && d.SurveyPaymentId.HasValue)
            .GroupBy(d => d.SurveyPaymentId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.ReconciledAt).ThenByDescending(d => d.Id).First());

        var eligibleReceiptIds = new HashSet<Guid>();
        var eligibleGrossReceipts = 0m;

        foreach (var receipt in receipts)
        {
            V3ReconciliationDecisionProjection? decision = null;
            if (!decisionsByReceipt.TryGetValue(receipt.Id, out decision) &&
                receipt.SurveyPaymentId.HasValue)
            {
                decisionsByPayment.TryGetValue(receipt.SurveyPaymentId.Value, out decision);
            }

            if (receipt.DepositObligationId.HasValue)
            {
                // OrderDeposit receipt
                if (decision is { DispositionKind: SurveyReconciliationDispositionKind.KeepExcluded or SurveyReconciliationDispositionKind.RouteToRefund })
                    continue;
                if (decision is { DispositionKind: SurveyReconciliationDispositionKind.AllocateToCurrentInvoice })
                {
                    if (currentInvoiceRevisionId.HasValue && decision.TargetInvoiceRevisionId != currentInvoiceRevisionId.Value)
                        continue;
                    eligibleReceiptIds.Add(receipt.Id);
                    eligibleGrossReceipts += decision.Amount;
                }
                else if (!receipt.RequiresReconciliation)
                {
                    eligibleReceiptIds.Add(receipt.Id);
                    eligibleGrossReceipts += receipt.Amount;
                }
            }
            else
            {
                // FinalBalance receipt — exact parity with SurveyInvoiceFunding.cs lines 542-603
                if (decision is { DispositionKind: SurveyReconciliationDispositionKind.AllocateToCurrentInvoice })
                {
                    if (currentInvoiceRevisionId.HasValue && decision.TargetInvoiceRevisionId == currentInvoiceRevisionId.Value)
                    {
                        eligibleReceiptIds.Add(receipt.Id);
                        eligibleGrossReceipts += decision.Amount;
                    }
                }
                else if (decision is { DispositionKind: SurveyReconciliationDispositionKind.RouteToRefund or SurveyReconciliationDispositionKind.KeepExcluded })
                {
                    continue;
                }
                else if (receipt.RequiresReconciliation)
                {
                    continue;
                }
                else if (currentInvoiceRevisionId.HasValue && receipt.InvoiceRevisionId == currentInvoiceRevisionId.Value)
                {
                    eligibleReceiptIds.Add(receipt.Id);
                    eligibleGrossReceipts += receipt.Amount;
                }
            }
        }

        var eligibleCompletedRefunds = 0m;
        var completedDecisionIds = new HashSet<Guid>();
        foreach (var refund in completedRefunds)
        {
            completedDecisionIds.Add(refund.OriginDecisionId);
            if (!refund.FundingReceiptId.HasValue || eligibleReceiptIds.Contains(refund.FundingReceiptId.Value))
            {
                eligibleCompletedRefunds += refund.Amount;
            }
        }

        foreach (var quality in unlinkedQualityRefunds)
        {
            if (!completedDecisionIds.Contains(quality.CaseId))
            {
                eligibleCompletedRefunds += quality.Amount;
            }
        }

        var eligibleReversals = 0m;
        foreach (var reversal in reversals)
        {
            var cash = reversal.CashAmount is null
                ? reversal.Amount
                : reversal.FundingReceiptId.HasValue ? reversal.CashAmount.Value : 0m;
            if (!reversal.FundingReceiptId.HasValue || eligibleReceiptIds.Contains(reversal.FundingReceiptId.Value))
            {
                eligibleReversals += cash;
            }
        }

        return ComputeNetPaidAmount(eligibleGrossReceipts, eligibleCompletedRefunds, eligibleReversals);
    }
}

public sealed record V3FundingReceiptProjection(
    Guid Id,
    Guid SurveyOrderId,
    Guid? DepositObligationId,
    Guid? SurveyPaymentId,
    Guid? InvoiceRevisionId,
    bool RequiresReconciliation,
    decimal Amount);

public sealed record V3ReconciliationDecisionProjection(
    Guid Id,
    Guid SurveyOrderId,
    Guid? FundingReceiptId,
    Guid? SurveyPaymentId,
    SurveyReconciliationDispositionKind DispositionKind,
    Guid? TargetInvoiceRevisionId,
    decimal Amount,
    DateTimeOffset ReconciledAt);

public sealed record V3CompletedRefundProjection(
    Guid SurveyOrderId,
    Guid OriginDecisionId,
    Guid? FundingReceiptId,
    decimal Amount);

public sealed record V3UnlinkedQualityRefundProjection(
    Guid SurveyOrderId,
    Guid CaseId,
    decimal Amount);

public sealed record V3FundingReversalProjection(
    Guid SurveyOrderId,
    Guid? FundingReceiptId,
    decimal Amount,
    decimal? CashAmount);

