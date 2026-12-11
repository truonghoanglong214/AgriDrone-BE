using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Persistence.Pagination;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class V3TenantOwnerSurveyOrderQueries(AgriDroneSchemaDbContext context, TimeProvider clock)
    : IV3TenantOwnerSurveyOrderQueries
{
    public async Task<PagedResult<V3TenantOwnerSurveyOrderItem>> GetPageAsync(
        Guid tenantId,
        SurveyOrderStatus? status,
        PagedRequest page,
        CancellationToken cancellationToken)
    {
        var orders = await SelectOrders(tenantId, status: status).ToPagedResultAsync(page, cancellationToken);
        var now = clock.GetUtcNow();
        var orderScopes = orders.Items.Select(o => (o.SurveyOrderId, o.CurrentInvoiceRevisionId)).ToArray();
        var enrichment = await V3OrderSummaryEnrichment.LoadAsync(context, orderScopes, cancellationToken);

        return new PagedResult<V3TenantOwnerSurveyOrderItem>(
            orders.Items.Select(order => order.ToItem(now, enrichment)).ToArray(),
            orders.PageNumber,
            orders.PageSize,
            orders.TotalCount);
    }

    public async Task<V3TenantOwnerSurveyOrderItem?> GetByIdAsync(
        Guid tenantId,
        Guid surveyOrderId,
        CancellationToken cancellationToken)
    {
        var order = await SelectOrders(tenantId, surveyOrderId: surveyOrderId).SingleOrDefaultAsync(cancellationToken);
        if (order is null)
            return null;

        var enrichment = await V3OrderSummaryEnrichment.LoadAsync(
            context, [(order.SurveyOrderId, order.CurrentInvoiceRevisionId)], cancellationToken);
        return order.ToItem(clock.GetUtcNow(), enrichment);
    }

    public async Task<IReadOnlyList<V3OrderFlightItem>?> GetFlightsAsync(
        Guid tenantId,
        Guid surveyOrderId,
        CancellationToken cancellationToken)
    {
        var exists = await (
            from order in context.Set<SurveyOrder>().AsNoTracking()
            join farm in context.Set<Farm>().AsNoTracking()
                on new { order.TenantId, order.FarmId } equals new { farm.TenantId, FarmId = farm.Id }
            where order.Id == surveyOrderId
                  && order.TenantId == tenantId
                  && order.Scope == ContractScope.V3
                  && farm.DeletedAt == null
            select order.Id)
            .AnyAsync(cancellationToken);

        if (!exists)
            return null;

        var attempts = await context.Set<CaptureAttempt>().AsNoTracking()
            .Where(attempt => attempt.OrderId == surveyOrderId && attempt.TenantId == tenantId)
            .OrderBy(attempt => attempt.AttemptIndex)
            .ThenBy(attempt => attempt.Id)
            .Select(attempt => new CaptureAttemptFlightProjection(
                attempt.Id,
                attempt.OrderId,
                attempt.AttemptIndex,
                attempt.Status,
                attempt.MappingSourceAttemptId,
                attempt.SupersededAttemptId,
                attempt.StartedAt,
                attempt.EndedAt))
            .ToListAsync(cancellationToken);

        return V3OrderFlightRules.MapFlights(attempts);
    }

    private IQueryable<OwnerOrderProjection> SelectOrders(
        Guid tenantId,
        Guid? surveyOrderId = null,
        SurveyOrderStatus? status = null)
    {
        var scopedOrders = context.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.TenantId == tenantId && order.Scope == ContractScope.V3
                && (!surveyOrderId.HasValue || order.Id == surveyOrderId.Value)
                && (!status.HasValue || order.Status == status.Value));
        var currentAppointments = SystemManagerSurveyOrderQueries.SelectCurrentAppointments(scopedOrders);
        var snapshots = context.Set<SurveyOrderCommercialSnapshot>().AsNoTracking();
        var attempts = context.Set<CaptureAttempt>().AsNoTracking();
        var requests = context.Set<SurveyRequest>().AsNoTracking();
        var depositObligations = context.Set<SurveyDepositObligation>().AsNoTracking();
        var invoices = context.Set<SurveyInvoiceRevision>().AsNoTracking();

        return from order in scopedOrders
               join farm in context.Set<Farm>().AsNoTracking() on new { order.TenantId, order.FarmId }
                   equals new { farm.TenantId, FarmId = farm.Id }
               join service in context.Set<SurveyService>().AsNoTracking() on order.SurveyServiceId equals service.Id
               join appointment in currentAppointments on order.Id equals appointment.SurveyOrderId into appointments
               from currentAppointment in appointments.DefaultIfEmpty()
               join snapshot in snapshots on order.Id equals snapshot.SurveyOrderId into commercialSnapshots
               from commercial in commercialSnapshots.DefaultIfEmpty()
               join request in requests on order.SurveyRequestId equals request.Id into requestJoin
               from surveyRequest in requestJoin.DefaultIfEmpty()
               join deposit in depositObligations on order.DepositObligationId equals deposit.Id into depositJoin
               from depositObligation in depositJoin.DefaultIfEmpty()
               join invoice in invoices on order.CurrentInvoiceRevisionId equals invoice.Id into invoiceJoin
               from currentInvoice in invoiceJoin.DefaultIfEmpty()
               where farm.DeletedAt == null && service.Scope == ContractScope.V3
               orderby order.CreatedAt descending, order.Id descending
               select new OwnerOrderProjection(
                   order.Id,
                   order.OrderNumber,
                   farm.Id,
                   farm.Name,
                   service.Code,
                   service.Name,
                   order.Status,
                   order.Version,
                   order.CreatedAt,
                   order.UpdatedAt,
                   currentAppointment == null
                       ? null
                       : new TenantOwnerCurrentAppointmentItem(
                           currentAppointment.Id,
                           currentAppointment.Purpose,
                           currentAppointment.ProposedStartAt,
                           currentAppointment.ProposedEndAt,
                           currentAppointment.Status,
                           currentAppointment.Version),
                   commercial == null ? null : (int?)commercial.OwnerCancellationCutoffHours,
                   order.LastOwnerConfirmedCaptureStartAt,
                   attempts.Any(attempt => attempt.OrderId == order.Id && attempt.StartedAt != null),
                   order.Appointments.Any(appointment => appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                       appointment.Status == SurveyAppointmentStatus.Confirmed),
                   order.Appointments
                       .Where(appointment => appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                           appointment.Status == SurveyAppointmentStatus.Proposed)
                       .OrderByDescending(appointment => appointment.RevisionNumber)
                       .ThenBy(appointment => appointment.Id)
                       .Select(appointment => (DateTimeOffset?)appointment.ProposedStartAt)
                       .FirstOrDefault(),
                   surveyRequest == null ? null : (SurveyRequestKind?)surveyRequest.Kind,
                   commercial == null ? null : (decimal?)commercial.PricePerPole,
                   commercial == null ? null : commercial.MappingPricePerPole,
                   commercial == null ? null : commercial.PlantHealthPricePerPole,
                   depositObligation != null
                       ? (decimal?)depositObligation.Amount
                       : commercial == null ? null : (decimal?)commercial.DepositAmount,
                   commercial != null ? commercial.Currency : (order.Currency ?? "VND"),
                   order.CurrentInvoiceRevisionId,
                   currentInvoice == null ? null : (decimal?)currentInvoice.TotalAmount,
                   commercial == null ? null : commercial.PricingConfigId,
                   commercial == null ? null : commercial.PricingConfigVersion,
                   commercial == null ? null : commercial.DistanceKm,
                   commercial == null ? null : commercial.DistanceSource,
                   commercial == null ? null : commercial.MinimumTripFee,
                   commercial == null ? null : commercial.TravelFee,
                   commercial == null ? null : commercial.DepositServicePart);
    }

    private sealed record OwnerOrderProjection(
        Guid SurveyOrderId,
        string OrderNumber,
        Guid FarmId,
        string FarmName,
        string ServiceCode,
        string ServiceName,
        SurveyOrderStatus Status,
        uint OrderVersion,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        TenantOwnerCurrentAppointmentItem? CurrentAppointment,
        int? CutoffHours,
        DateTimeOffset? LastOwnerConfirmedCaptureStartAt,
        bool HasStartedCapture,
        bool HasConfirmedCaptureAppointment,
        DateTimeOffset? ProposedCaptureStartAt,
        SurveyRequestKind? RequestKind,
        decimal? PricePerPole,
        decimal? MappingPricePerPole,
        decimal? PlantHealthPricePerPole,
        decimal? DepositAmount,
        string Currency,
        Guid? CurrentInvoiceRevisionId,
        decimal? InvoiceTotalAmount,
        Guid? PricingConfigId,
        int? PricingConfigVersion,
        decimal? DistanceKm,
        string? DistanceSource,
        decimal? MinimumTripFee,
        decimal? TravelFee,
        decimal? DepositServicePart)
    {
        public V3TenantOwnerSurveyOrderItem ToItem(DateTimeOffset now, V3OrderSummaryEnrichment enrichment)
        {
            var hours = CutoffHours.GetValueOrDefault();
            var deadline = OwnerCancellationDeadline.Calculate(LastOwnerConfirmedCaptureStartAt, hours);
            var proposedDeadline = OwnerCancellationDeadline.Calculate(ProposedCaptureStartAt, hours);
            var canCancelDirectly = CutoffHours.HasValue &&
                SurveyOrder.IsDirectOwnerCancellationStatus(Status) &&
                !HasStartedCapture &&
                (hours == 0 || !HasConfirmedCaptureAppointment || LastOwnerConfirmedCaptureStartAt.HasValue) &&
                (!deadline.HasValue || now < deadline.Value);

            var orderAttempts = enrichment.GetAttempts(SurveyOrderId);
            var (flightCount, completedFlightCount) = V3OrderFlightRules.CountFlights(orderAttempts);
            var paidAmount = enrichment.GetPaidAmount(SurveyOrderId);
            decimal? dueAmount = InvoiceTotalAmount.HasValue
                ? Status == SurveyOrderStatus.Completed
                    ? 0m
                    : Math.Max(0m, InvoiceTotalAmount.Value - paidAmount)
                : null;

            var isCombo = string.Equals(ServiceCode, "COMBO", StringComparison.OrdinalIgnoreCase);
            var appointment = CurrentAppointment is null
                ? null
                : CurrentAppointment with
                {
                    FlightType = V3OrderFlightRules.ResolveAppointmentFlightType(CurrentAppointment.Purpose, orderAttempts)
                };

            return new V3TenantOwnerSurveyOrderItem(
                SurveyOrderId: SurveyOrderId,
                OrderNumber: OrderNumber,
                FarmId: FarmId,
                FarmName: FarmName,
                ServiceCode: ServiceCode,
                ServiceName: ServiceName,
                Status: Status,
                OrderVersion: OrderVersion,
                CreatedAt: CreatedAt,
                UpdatedAt: UpdatedAt,
                CurrentAppointment: appointment,
                CanCancelDirectly: canCancelDirectly,
                CancellationDeadlineAt: deadline,
                ProposedAppointmentCancellationDeadlineAt: proposedDeadline,
                RequestKind: V3OrderFlightRules.MapRequestKind(RequestKind),
                FlightCount: flightCount,
                CompletedFlightCount: completedFlightCount,
                PricePerPole: PricePerPole,
                MappingPricePerPole: isCombo ? MappingPricePerPole : null,
                PlantHealthPricePerPole: isCombo ? PlantHealthPricePerPole : null,
                DepositAmount: DepositAmount,
                Currency: Currency,
                InvoiceTotalAmount: InvoiceTotalAmount,
                PaidAmount: paidAmount,
                DueAmount: dueAmount,
                PricingConfigId: PricingConfigId,
                PricingConfigVersion: PricingConfigVersion,
                DistanceKm: DistanceKm,
                DistanceSource: DistanceSource,
                MinimumTripFee: MinimumTripFee,
                TravelFee: TravelFee,
                DepositServicePart: DepositServicePart);
        }
    }
}

internal sealed class V3OrderSummaryEnrichment
{
    private static readonly CaptureAttemptFlightProjection[] EmptyAttempts = [];
    private readonly Dictionary<Guid, CaptureAttemptFlightProjection[]> _attemptsByOrder;
    private readonly Dictionary<Guid, decimal> _paidAmountByOrder;

    private V3OrderSummaryEnrichment(
        Dictionary<Guid, CaptureAttemptFlightProjection[]> attemptsByOrder,
        Dictionary<Guid, decimal> paidAmountByOrder)
    {
        _attemptsByOrder = attemptsByOrder;
        _paidAmountByOrder = paidAmountByOrder;
    }

    public IReadOnlyList<CaptureAttemptFlightProjection> GetAttempts(Guid orderId) =>
        _attemptsByOrder.TryGetValue(orderId, out var list) ? list : EmptyAttempts;

    public decimal GetPaidAmount(Guid orderId) =>
        _paidAmountByOrder.TryGetValue(orderId, out var amount) ? amount : 0m;

    public static async Task<V3OrderSummaryEnrichment> LoadAsync(
        AgriDroneSchemaDbContext context,
        (Guid OrderId, Guid? CurrentInvoiceRevisionId)[] orderScopes,
        CancellationToken cancellationToken)
    {
        if (orderScopes.Length == 0)
            return new([], []);

        var orderIds = orderScopes.Select(x => x.OrderId).Distinct().ToArray();

        var attempts = await context.Set<CaptureAttempt>().AsNoTracking()
            .Where(a => orderIds.Contains(a.OrderId))
            .OrderBy(a => a.OrderId)
            .ThenBy(a => a.AttemptIndex)
            .ThenBy(a => a.Id)
            .Select(a => new CaptureAttemptFlightProjection(
                a.Id,
                a.OrderId,
                a.AttemptIndex,
                a.Status,
                a.MappingSourceAttemptId,
                a.SupersededAttemptId,
                a.StartedAt,
                a.EndedAt))
            .ToListAsync(cancellationToken);

        var attemptsByOrder = attempts
            .GroupBy(a => a.OrderId)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var receipts = await context.Set<SurveyFundingReceipt>().AsNoTracking()
            .Where(r => orderIds.Contains(r.SurveyOrderId))
            .Select(r => new V3FundingReceiptProjection(
                r.Id,
                r.SurveyOrderId,
                r.DepositObligationId,
                r.SurveyPaymentId,
                r.InvoiceRevisionId,
                r.RequiresReconciliation,
                r.Amount))
            .ToListAsync(cancellationToken);

        var decisions = await context.Set<SurveyFundingReconciliationDecision>().AsNoTracking()
            .Where(d => orderIds.Contains(d.SurveyOrderId))
            .Select(d => new V3ReconciliationDecisionProjection(
                d.Id,
                d.SurveyOrderId,
                d.FundingReceiptId,
                d.SurveyPaymentId,
                d.DispositionKind,
                d.TargetInvoiceRevisionId,
                d.Amount,
                d.ReconciledAt))
            .ToListAsync(cancellationToken);

        var completedRefunds = await context.Set<SurveyRefundObligation>().AsNoTracking()
            .Where(r => orderIds.Contains(r.SurveyOrderId) && r.CompletedAt != null)
            .Select(r => new V3CompletedRefundProjection(
                r.SurveyOrderId,
                r.OriginDecisionId,
                r.FundingReceiptId,
                r.Amount))
            .ToListAsync(cancellationToken);

        var qualityRefunds = await context.Set<QualityRefundCase>().AsNoTracking()
            .Where(q => orderIds.Contains(q.SurveyOrderId) && q.TransferredAt != null && q.ApprovedAmount != null)
            .Select(q => new V3UnlinkedQualityRefundProjection(
                q.SurveyOrderId,
                q.Id,
                q.ApprovedAmount!.Value))
            .ToListAsync(cancellationToken);

        var reversals = await context.Set<SurveyFundingReversal>().AsNoTracking()
            .Where(r => orderIds.Contains(r.SurveyOrderId))
            .Select(r => new V3FundingReversalProjection(
                r.SurveyOrderId,
                r.FundingReceiptId,
                r.Amount,
                r.CashAmount))
            .ToListAsync(cancellationToken);

        var receiptsByOrder = receipts.GroupBy(r => r.SurveyOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<V3FundingReceiptProjection>)g.ToArray());
        var decisionsByOrder = decisions.GroupBy(d => d.SurveyOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<V3ReconciliationDecisionProjection>)g.ToArray());
        var refundsByOrder = completedRefunds.GroupBy(r => r.SurveyOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<V3CompletedRefundProjection>)g.ToArray());
        var qualityByOrder = qualityRefunds.GroupBy(q => q.SurveyOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<V3UnlinkedQualityRefundProjection>)g.ToArray());
        var reversalsByOrder = reversals.GroupBy(r => r.SurveyOrderId).ToDictionary(g => g.Key, g => (IReadOnlyList<V3FundingReversalProjection>)g.ToArray());

        var paidByOrder = new Dictionary<Guid, decimal>(orderScopes.Length);
        foreach (var (orderId, currentInvoiceRevisionId) in orderScopes)
        {
            paidByOrder[orderId] = V3OrderFlightRules.ComputeEligibleNetPaid(
                currentInvoiceRevisionId,
                receiptsByOrder.GetValueOrDefault(orderId, []),
                decisionsByOrder.GetValueOrDefault(orderId, []),
                refundsByOrder.GetValueOrDefault(orderId, []),
                qualityByOrder.GetValueOrDefault(orderId, []),
                reversalsByOrder.GetValueOrDefault(orderId, []));
        }

        return new V3OrderSummaryEnrichment(attemptsByOrder, paidByOrder);
    }
}
