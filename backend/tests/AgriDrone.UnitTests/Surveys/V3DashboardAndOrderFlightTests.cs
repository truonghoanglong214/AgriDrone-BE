using AgriDrone.Modules.Surveys.Application.Abstractions.Invoices;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Features.Catalogue.GetPublicCatalogueV3;
using AgriDrone.Modules.Surveys.Application.Features.Invoices.GetManagerSurveyOrderInvoice;
using AgriDrone.Modules.Surveys.Application.Features.Invoices.GetTenantOwnerSurveyOrderInvoice;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetV3SystemAdminOrders;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetV3TenantOwnerOrders;
using AgriDrone.Modules.Surveys.Application.Features.Payments.GetSurveyPaymentHistory;
using AgriDrone.Modules.Surveys.Application.Features.Payments.GetSystemAdminSurveyPaymentHistory;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Pagination;
using Xunit;

namespace AgriDrone.UnitTests.Surveys;

public sealed class V3DashboardAndOrderFlightTests
{
    private static readonly Guid OrderId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void MapFlightsEvaluatesSupersededBeforeMappingSourceAndCoversBothReflightTriggers()
    {
        var mapAttemptId = Guid.NewGuid();
        var mapFailedReflightId = Guid.NewGuid();
        var diseaseAttemptId = Guid.NewGuid();
        var diseaseQualityReflightId = Guid.NewGuid();

        var attempts = new[]
        {
            // Intentionally unsorted to verify deterministic attemptIndex ASC ordering
            new CaptureAttemptFlightProjection(
                diseaseQualityReflightId, OrderId, 4, CaptureAttemptStatus.Accepted,
                MappingSourceAttemptId: mapFailedReflightId,
                SupersededAttemptId: diseaseAttemptId,
                DateTimeOffset.Parse("2026-11-14T00:45:00Z", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse("2026-11-14T01:30:00Z", System.Globalization.CultureInfo.InvariantCulture)),
            new CaptureAttemptFlightProjection(
                mapAttemptId, OrderId, 1, CaptureAttemptStatus.FlightFailed,
                MappingSourceAttemptId: null,
                SupersededAttemptId: null,
                DateTimeOffset.Parse("2026-11-12T01:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse("2026-11-12T01:15:00Z", System.Globalization.CultureInfo.InvariantCulture)),
            new CaptureAttemptFlightProjection(
                diseaseAttemptId, OrderId, 3, CaptureAttemptStatus.ReflightRequired,
                MappingSourceAttemptId: mapFailedReflightId,
                SupersededAttemptId: null,
                DateTimeOffset.Parse("2026-11-13T01:20:00Z", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse("2026-11-13T02:15:00Z", System.Globalization.CultureInfo.InvariantCulture)),
            new CaptureAttemptFlightProjection(
                mapFailedReflightId, OrderId, 2, CaptureAttemptStatus.Accepted,
                MappingSourceAttemptId: null,
                SupersededAttemptId: mapAttemptId,
                DateTimeOffset.Parse("2026-11-12T02:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                DateTimeOffset.Parse("2026-11-12T03:00:00Z", System.Globalization.CultureInfo.InvariantCulture))
        };

        var flights = V3OrderFlightRules.MapFlights(attempts);

        Assert.Equal([1, 2, 3, 4], flights.Select(f => f.AttemptIndex).ToArray());

        // #1: MAP failed
        Assert.Equal("MAP", flights[0].FlightType);
        Assert.Equal("MAP", flights[0].BaseFlightType);
        Assert.False(flights[0].IsReflight);
        Assert.False(flights[0].IsFreeReflight);
        Assert.Null(flights[0].ReflightTriggerStatus);
        Assert.Equal("FLIGHT_FAILED", flights[0].Status);

        // #2: MAP reflight triggered by FLIGHT_FAILED (free)
        Assert.Equal("REFLIGHT", flights[1].FlightType);
        Assert.Equal("MAP", flights[1].BaseFlightType);
        Assert.True(flights[1].IsReflight);
        Assert.True(flights[1].IsFreeReflight);
        Assert.Equal("FLIGHT_FAILED", flights[1].ReflightTriggerStatus);
        Assert.Equal("ACCEPTED", flights[1].Status);

        // #3: DISEASE_CAPTURE needing quality reflight
        Assert.Equal("DISEASE_CAPTURE", flights[2].FlightType);
        Assert.Equal("DISEASE_CAPTURE", flights[2].BaseFlightType);
        Assert.False(flights[2].IsReflight);
        Assert.Equal("REFLIGHT_REQUIRED", flights[2].Status);

        // #4: DISEASE_CAPTURE reflight — MUST be REFLIGHT even though MappingSourceAttemptId is set
        Assert.Equal("REFLIGHT", flights[3].FlightType);
        Assert.Equal("DISEASE_CAPTURE", flights[3].BaseFlightType);
        Assert.True(flights[3].IsReflight);
        Assert.True(flights[3].IsFreeReflight);
        Assert.Equal("REFLIGHT_REQUIRED", flights[3].ReflightTriggerStatus);
        Assert.Equal("ACCEPTED", flights[3].Status);
    }

    [Fact]
    public void CountFlightsExcludesPlannedPreflightReadyAndCancelledAndCountsAcceptedAsCompleted()
    {
        var allStatuses = Enum.GetValues<CaptureAttemptStatus>();
        Assert.Equal(10, allStatuses.Length);

        var attempts = allStatuses
            .Select((status, index) => new CaptureAttemptFlightProjection(
                Guid.NewGuid(), OrderId, index + 1, status, null, null, null, null))
            .ToArray();

        var (flightCount, completedFlightCount) = V3OrderFlightRules.CountFlights(attempts);

        // 10 total - 3 non-flown (Planned, PreflightReady, Cancelled) = 7 flown; 1 Accepted
        Assert.Equal(7, flightCount);
        Assert.Equal(1, completedFlightCount);

        // Every enum member maps cleanly to SCREAMING_SNAKE_CASE
        var codes = allStatuses.Select(V3OrderFlightRules.ToStatusCode).ToHashSet();
        Assert.Equal(
            ["PLANNED", "PREFLIGHT_READY", "IN_FLIGHT", "AWAITING_UPLOAD", "UPLOADED",
             "PROCESSING", "ACCEPTED", "REFLIGHT_REQUIRED", "FLIGHT_FAILED", "CANCELLED"],
            codes);
    }

    [Fact]
    public void ResolveAppointmentFlightTypePreservesBranchAndDetectsReflight()
    {
        var map1 = Guid.NewGuid();
        var mapReflight = Guid.NewGuid();
        var disease1 = Guid.NewGuid();

        var attempts = new[]
        {
            new CaptureAttemptFlightProjection(map1, OrderId, 1, CaptureAttemptStatus.ReflightRequired, null, null, null, null),
            new CaptureAttemptFlightProjection(mapReflight, OrderId, 2, CaptureAttemptStatus.Planned, null, map1, null, null),
            new CaptureAttemptFlightProjection(disease1, OrderId, 3, CaptureAttemptStatus.Planned, mapReflight, null, null, null)
        };

        Assert.Equal("REFLIGHT", V3OrderFlightRules.ResolveAppointmentFlightType(SurveyAppointmentPurpose.Capture, attempts));
        Assert.Equal("DISEASE_CAPTURE", V3OrderFlightRules.ResolveAppointmentFlightType(SurveyAppointmentPurpose.DiseaseCapture, attempts));
        Assert.Equal("MAP", V3OrderFlightRules.ResolveAppointmentFlightType(SurveyAppointmentPurpose.Capture, []));
    }

    [Fact]
    public void RequestKindAndNetPaidAmountFollowV3Rules()
    {
        Assert.Equal("FIRST", V3OrderFlightRules.MapRequestKind(SurveyRequestKind.NewCustomer));
        Assert.Equal("FIRST", V3OrderFlightRules.MapRequestKind(SurveyRequestKind.ExistingTenantNewFarm));
        Assert.Equal("FOLLOW_UP", V3OrderFlightRules.MapRequestKind(SurveyRequestKind.ExistingFarmSurvey));
        Assert.Null(V3OrderFlightRules.MapRequestKind(null));

        Assert.Equal(1_900_000m, V3OrderFlightRules.ComputeNetPaidAmount(2_400_000m, 300_000m, 200_000m));
        Assert.Equal(0m, V3OrderFlightRules.ComputeNetPaidAmount(500_000m, 600_000m, 0m));
    }

    [Fact]
    public async Task OwnerFlightsHandlerEnforcesTenantIsolationAndReturnsNotFoundForMissingOrder()
    {
        var stubQueries = new StubOwnerOrderQueries();
        var handler = new GetV3TenantOwnerOrdersQueryHandler(stubQueries, new StubContext(TenantId));

        var missing = await handler.Handle(new GetV3TenantOwnerOrderFlightsQuery(OrderId), CancellationToken.None);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        var forbiddenHandler = new GetV3TenantOwnerOrdersQueryHandler(stubQueries, new StubContext(null));
        var forbidden = await forbiddenHandler.Handle(new GetV3TenantOwnerOrderFlightsQuery(OrderId), CancellationToken.None);
        Assert.True(forbidden.IsFailure);
        Assert.Equal(ErrorType.Forbidden, forbidden.Error.Type);
    }

    [Fact]
    public async Task AdminOrdersValidatorAndHandlerNormalizeFiltersAndDelegateInvoice()
    {
        var validator = new GetV3SystemAdminOrdersQueryValidator();
        var invalid = await validator.ValidateAsync(new GetV3SystemAdminOrdersQuery(1, 20, null, null, null, null, null, "UNKNOWN"));
        Assert.False(invalid.IsValid);

        var valid = await validator.ValidateAsync(new GetV3SystemAdminOrdersQuery(1, 20, OrderId, "SO-1", SurveyOrderStatus.AwaitingSettlement, TenantId, null, "combo"));
        Assert.True(valid.IsValid);

        var adminQueries = new StubAdminOrderQueries();
        var invoiceQueries = new StubInvoiceQueries();
        var handler = new GetV3SystemAdminOrdersQueryHandler(adminQueries, invoiceQueries);

        var pageResult = await handler.Handle(
            new GetV3SystemAdminOrdersQuery(1, 20, OrderId, " SO-1 ", null, null, null, "combo"),
            CancellationToken.None);
        Assert.True(pageResult.IsSuccess);
        Assert.Equal(OrderId, adminQueries.LastFilter!.OrderId);
        Assert.Equal("SO-1", adminQueries.LastFilter.OrderNumber);
        Assert.Equal("COMBO", adminQueries.LastFilter.ServiceCode);

        var invoiceResult = await handler.Handle(new GetV3SystemAdminOrderInvoiceQuery(OrderId), CancellationToken.None);
        Assert.True(invoiceResult.IsSuccess);
        Assert.Null(invoiceResult.Value.CheckoutToken);
        Assert.Equal(500_000m, invoiceResult.Value.DepositCreditedAmount);
        Assert.Equal(500_000m, invoiceResult.Value.PaidAmount);
    }

    [Fact]
    public async Task PublicCatalogueV3PassesComponentRatesForComboAndNullForMap()
    {
        var now = DateTimeOffset.Parse("2026-11-10T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var stub = new StubCatalogueQueries(new PublicCatalogueV3Result(
            EvaluatedAt: now,
            IsBookable: true,
            PolicySummary: new PublicCatalogueV3PolicySummary(Guid.NewGuid(), 1, "fp", "VND", 7, "Asia/Ho_Chi_Minh", true, true, true, 1, 24),
            SharedDeposit: new PublicCatalogueV3SharedDeposit(Guid.NewGuid(), 1, 500_000m, "VND"),
            Services:
            [
                new PublicCatalogueV3ServiceItem(Guid.NewGuid(), "MAP", Guid.NewGuid(), 1, "Chỉ bay bản đồ", "Map", true, false, Guid.NewGuid(), 1, 3000m, "VND", [], null, null),
                new PublicCatalogueV3ServiceItem(Guid.NewGuid(), "COMBO", Guid.NewGuid(), 1, "Combo bản đồ + khảo sát sức khỏe cây", "Combo", true, true, Guid.NewGuid(), 1, 5000m, "VND", [], 3000m, 2000m)
            ]));

        var handler = new GetPublicCatalogueV3QueryHandler(stub, new FixedTimeProvider(now));
        var result = await handler.Handle(new GetPublicCatalogueV3Query(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var map = Assert.Single(result.Value!.Services, s => s.Code == "MAP");
        var combo = Assert.Single(result.Value.Services, s => s.Code == "COMBO");
        Assert.Null(map.MappingPricePerPole);
        Assert.Null(map.PlantHealthPricePerPole);
        Assert.Equal(3000m, combo.MappingPricePerPole);
        Assert.Equal(2000m, combo.PlantHealthPricePerPole);
    }

    [Fact]
    public void ComputeEligibleNetPaidExcludesPendingReconciliationExcludedAndStaleInvoiceReceipts()
    {
        var currentInvoiceId = Guid.NewGuid();
        var oldInvoiceId = Guid.NewGuid();
        var depositObligationId = Guid.NewGuid();
        var depositReceiptId = Guid.NewGuid();
        var pendingReconciliationReceiptId = Guid.NewGuid();
        var keepExcludedReceiptId = Guid.NewGuid();
        var routeToRefundReceiptId = Guid.NewGuid();
        var staleInvoiceReceiptId = Guid.NewGuid();
        var reconciledToCurrentReceiptId = Guid.NewGuid();
        var t0 = DateTimeOffset.Parse("2026-11-15T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

        var receipts = new[]
        {
            // Valid deposit: counted (500,000)
            new V3FundingReceiptProjection(depositReceiptId, OrderId, depositObligationId, Guid.NewGuid(), null, false, 500_000m),
            // Balance receipt still pending reconciliation: MUST NOT be counted
            new V3FundingReceiptProjection(pendingReconciliationReceiptId, OrderId, null, Guid.NewGuid(), currentInvoiceId, true, 1_900_000m),
            // Balance receipt marked KeepExcluded: MUST NOT be counted
            new V3FundingReceiptProjection(keepExcludedReceiptId, OrderId, null, Guid.NewGuid(), currentInvoiceId, true, 400_000m),
            // Balance receipt marked RouteToRefund: MUST NOT be counted
            new V3FundingReceiptProjection(routeToRefundReceiptId, OrderId, null, Guid.NewGuid(), currentInvoiceId, true, 300_000m),
            // Balance receipt for superseded invoice revision without reconciliation: MUST NOT be counted
            new V3FundingReceiptProjection(staleInvoiceReceiptId, OrderId, null, Guid.NewGuid(), oldInvoiceId, false, 1_000_000m),
            // Late receipt reconciled via AllocateToCurrentInvoice to currentInvoiceId: counted with decision amount (200,000)
            new V3FundingReceiptProjection(reconciledToCurrentReceiptId, OrderId, null, Guid.NewGuid(), oldInvoiceId, true, 250_000m)
        };

        var decisions = new[]
        {
            new V3ReconciliationDecisionProjection(Guid.NewGuid(), OrderId, keepExcludedReceiptId, null, SurveyReconciliationDispositionKind.KeepExcluded, null, 0m, t0),
            new V3ReconciliationDecisionProjection(Guid.NewGuid(), OrderId, routeToRefundReceiptId, null, SurveyReconciliationDispositionKind.RouteToRefund, null, 300_000m, t0),
            new V3ReconciliationDecisionProjection(Guid.NewGuid(), OrderId, reconciledToCurrentReceiptId, null, SurveyReconciliationDispositionKind.AllocateToCurrentInvoice, currentInvoiceId, 200_000m, t0)
        };

        var eligiblePaid = V3OrderFlightRules.ComputeEligibleNetPaid(
            currentInvoiceId, receipts, decisions, [], [], []);

        // Only deposit (500,000) + reconciled-to-current (200,000) = 700,000; due on 2,400,000 invoice is 1,700,000 (NOT 0!)
        Assert.Equal(700_000m, eligiblePaid);
        Assert.Equal(1_700_000m, Math.Max(0m, 2_400_000m - eligiblePaid));
    }

    [Fact]
    public async Task PaymentHistoryHandlerForwardsRequiredV3ScopeForOwnerAndAdmin()
    {
        var repo = new RecordingPaymentHistoryRepository();
        var handler = new GetSurveyPaymentHistoryQueryHandler(new PassThroughPaymentUnitOfWork(), repo, new StubContext(TenantId));

        var ownerResult = await handler.Handle(new GetSurveyPaymentHistoryQuery(OrderId, ContractScope.V3), CancellationToken.None);
        Assert.True(ownerResult.IsSuccess);
        Assert.Equal(ContractScope.V3, repo.LastOwnerScope);

        var adminResult = await handler.Handle(new GetSystemAdminSurveyPaymentHistoryQuery(OrderId, ContractScope.V3), CancellationToken.None);
        Assert.True(adminResult.IsSuccess);
        Assert.Equal(ContractScope.V3, repo.LastAdminScope);
    }

    private sealed class StubContext(Guid? tenantId) : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => tenantId;
        public Guid? ActorId => Guid.NewGuid();
        public Guid CorrelationId => Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }

    private sealed class StubOwnerOrderQueries : IV3TenantOwnerSurveyOrderQueries
    {
        public Task<PagedResult<V3TenantOwnerSurveyOrderItem>> GetPageAsync(Guid tenantId, SurveyOrderStatus? status, PagedRequest page, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<V3TenantOwnerSurveyOrderItem>([], page.PageNumber, page.PageSize, 0));

        public Task<V3TenantOwnerSurveyOrderItem?> GetByIdAsync(Guid tenantId, Guid surveyOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<V3TenantOwnerSurveyOrderItem?>(null);

        public Task<IReadOnlyList<V3OrderFlightItem>?> GetFlightsAsync(Guid tenantId, Guid surveyOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<V3OrderFlightItem>?>(null);
    }

    private sealed class StubAdminOrderQueries : IV3SystemAdminSurveyOrderQueries
    {
        public V3SystemAdminSurveyOrderFilter? LastFilter { get; private set; }

        public Task<PagedResult<V3SystemAdminSurveyOrderItem>> GetPageAsync(V3SystemAdminSurveyOrderFilter filter, PagedRequest page, CancellationToken cancellationToken)
        {
            LastFilter = filter;
            return Task.FromResult(new PagedResult<V3SystemAdminSurveyOrderItem>([], page.PageNumber, page.PageSize, 0));
        }

        public Task<V3SystemAdminSurveyOrderDetail?> GetByIdAsync(Guid surveyOrderId, CancellationToken cancellationToken) =>
            Task.FromResult<V3SystemAdminSurveyOrderDetail?>(null);
    }

    private sealed class StubInvoiceQueries : ISurveyInvoiceQueries
    {
        public Task<Result<ManagerSurveyOrderInvoiceResponse>> GetManagerInvoiceAsync(Guid orderId, Guid actorId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<TenantOwnerSurveyOrderInvoiceResponse>> GetTenantOwnerInvoiceAsync(Guid orderId, Guid actorId, Guid tenantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Result<TenantOwnerSurveyOrderInvoiceResponse>> GetSystemAdminInvoiceAsync(Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(new TenantOwnerSurveyOrderInvoiceResponse(
                orderId, "SO-1", "AWAITING_SETTLEMENT", 1, 480, 5000m, "VND", 2_400_000m, 1_900_000m,
                DateTimeOffset.UtcNow, null, null, 500_000m, 500_000m, 0m)));
    }

    private sealed class StubCatalogueQueries(PublicCatalogueV3Result result) : ISurveyCatalogueQueries
    {
        public Task<IReadOnlyList<PublicSurveyServiceCatalogueItem>> GetPublicCatalogueAsync(DateTimeOffset evaluatedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PublicCatalogueV3Result?> GetPublicCatalogueV3Async(DateTimeOffset evaluatedAt, CancellationToken cancellationToken = default) => Task.FromResult<PublicCatalogueV3Result?>(result);
        public Task<IReadOnlyList<SurveyServiceCatalogueItem>> GetCatalogueAsync(DateTimeOffset evaluatedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SurveyServicePriceHistoryItem>> GetPriceHistoryAsync(Guid surveyServiceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<EffectiveSurveyServicePrice?> GetEffectivePerPolePriceAsync(Guid surveyServiceId, DateTimeOffset evaluatedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasOverlappingPerPolePriceAsync(Guid surveyServiceId, DateTimeOffset effectiveFrom, DateTimeOffset? effectiveTo, Guid? excludingPriceId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class PassThroughPaymentUnitOfWork : ISurveyPaymentProcessingUnitOfWork
    {
        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) => operation(cancellationToken);

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void AddAuditLog(AuditLog auditLog) { }
    }

    private sealed class RecordingPaymentHistoryRepository : ISurveyPaymentProcessingRepository
    {
        public ContractScope? LastOwnerScope { get; private set; }
        public ContractScope? LastAdminScope { get; private set; }

        public Task<Result<IReadOnlyList<SurveyPayment>>> GetOwnerPaymentHistoryAsync(
            Guid surveyOrderId,
            Guid actorUserId,
            ContractScope? requiredScope = null,
            CancellationToken cancellationToken = default)
        {
            LastOwnerScope = requiredScope;
            return Task.FromResult(Result.Success<IReadOnlyList<SurveyPayment>>([]));
        }

        public Task<Result<IReadOnlyList<SurveyPayment>>> GetSystemAdminPaymentHistoryAsync(
            Guid surveyOrderId,
            ContractScope? requiredScope = null,
            CancellationToken cancellationToken = default)
        {
            LastAdminScope = requiredScope;
            return Task.FromResult(Result.Success<IReadOnlyList<SurveyPayment>>([]));
        }

        public Task<Result<SurveyPaymentOwnerState>> GetForOwnerInitiationAsync(Guid surveyOrderId, Guid actorUserId, DateTimeOffset evaluatedAt, PaymentPurpose purpose = PaymentPurpose.FinalBalance, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<SurveyPaymentEventState>> GetForProviderEventAsync(string provider, string providerReference, string deduplicationKey, string? providerTransactionId = null, (decimal Amount, string Currency)? receivedMoney = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<SurveyPriceAdjustmentRequestState>> GetForPriceAdjustmentRequestAsync(Guid surveyOrderId, Guid actorUserId, DateTimeOffset evaluatedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<SurveyPriceAdjustmentReviewState>> GetForPriceAdjustmentReviewAsync(Guid surveyOrderId, Guid adjustmentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<SurveyPaymentReconciliationState>> GetForReconciliationAsync(Guid paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void AddPayment(SurveyPayment payment) => throw new NotSupportedException();
        public void AddEvent(PaymentEvent paymentEvent) => throw new NotSupportedException();
        public void AddFundingReceipt(SurveyFundingReceipt receipt) => throw new NotSupportedException();
        public void AddFundingAllocation(SurveyFundingAllocation allocation) => throw new NotSupportedException();
        public void AddFundingReversal(SurveyFundingReversal reversal) => throw new NotSupportedException();
        public void AddRefundObligation(SurveyRefundObligation obligation) => throw new NotSupportedException();
        public void AddPriceAdjustment(PriceAdjustment adjustment) => throw new NotSupportedException();
    }
}

