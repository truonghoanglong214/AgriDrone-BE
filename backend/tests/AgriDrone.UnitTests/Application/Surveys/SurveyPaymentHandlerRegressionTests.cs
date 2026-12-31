using System.Data.Common;
using System.Text.Json;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Features.Payments.InitiateSurveyPayment;
using AgriDrone.Modules.Surveys.Application.Features.Payments.ProcessSurveyPaymentEvent;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Xunit;

namespace AgriDrone.UnitTests.Application.Surveys;

public sealed class SurveyPaymentHandlerRegressionTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 12, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Actor = Guid.NewGuid();

    [Fact]
    public async Task ZeroBalanceSettlesWithoutCallingCheckout()
    {
        var order = PricedOrder(2, true);
        var handler = NewInitiationHandler(new Repository(order, null));
        var result = await handler.Handle(new InitiateSurveyPaymentCommand(order.Id, order.Version), default);
        Assert.True(result.IsSuccess);
        Assert.Equal(0m, result.Value.Amount);
        Assert.True(order.IsZeroBalanceSettled());
    }

    [Fact]
    public async Task FinalBalanceCannotBeInitiatedBeforeRequiredDepositIsPaid()
    {
        var order = PricedOrder(1000, false);
        var handler = NewInitiationHandler(new Repository(order, null));
        var result = await handler.Handle(new InitiateSurveyPaymentCommand(order.Id, order.Version), default);
        Assert.True(result.IsFailure);
        Assert.Equal(SurveyOrderStatus.AwaitingPayment, order.Status);
    }

    [Fact]
    public async Task CallbackConfirmsOutstandingBalanceAndIgnoresRepeat()
    {
        var order = PricedOrder(1000, true);
        var payment = NewPayment(order, 1500000m, PaymentPurpose.FinalBalance);
        var repository = new Repository(order, payment);
        var handler = new ProcessSurveyPaymentEventCommandHandler(
            new UnitOfWork(), repository, new Outbox(), new Context());
        using var payload = JsonDocument.Parse("{}");
        var command = new ProcessSurveyPaymentEventCommand("sepay", "REFERENCE", "EVENT-1",
            "payment.succeeded", 1500000m, "VND", Start.AddHours(9), Start.AddHours(10), payload);
        var first = await handler.Handle(command, default);
        Assert.True(first.IsSuccess);
        Assert.True(first.Value.TransitionApplied);
        Assert.Equal(SurveyOrderStatus.ReadyForPaidService, order.Status);
        var repeat = await handler.Handle(command, default);
        Assert.True(repeat.IsSuccess);
        Assert.True(repeat.Value.Duplicate);
    }

    [Fact]
    public async Task CancelledOrderCannotBeReactivatedByLateDepositCallback()
    {
        var order = NewOrder(false);
        order.Cancel(Start.AddHours(4));
        var payment = NewPayment(order, 500000m, PaymentPurpose.BaselineDeposit);
        var handler = new ProcessSurveyPaymentEventCommandHandler(
            new UnitOfWork(), new Repository(order, payment), new Outbox(), new Context());
        using var payload = JsonDocument.Parse("{}");
        var result = await handler.Handle(new ProcessSurveyPaymentEventCommand("sepay", "REFERENCE",
            "EVENT-LATE", "payment.succeeded", 500000m, "VND", Start.AddHours(9), Start.AddHours(10), payload), default);
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.TransitionApplied);
        Assert.Equal(SurveyOrderStatus.Cancelled, order.Status);
    }

    [Fact]
    public async Task RepaidDepositRestoresAnAlreadyPaidFinalBalanceWithoutNewCheckout()
    {
        var order = PricedOrder(1000, true);
        var payment = NewPayment(order, 1500000m, PaymentPurpose.FinalBalance);
        payment.Confirm("REFERENCE", Start.AddHours(6));
        order.MarkPaymentConfirmed(Start.AddHours(6));
        order.RevokeBaselineDeposit(Start.AddHours(7));
        order.RecordFollowUpDepositConfirmed(Guid.NewGuid(), 500000m, Start.AddHours(8));
        var result = await NewInitiationHandler(new Repository(order, payment)).Handle(
            new InitiateSurveyPaymentCommand(order.Id, order.Version), default);
        Assert.True(result.IsSuccess);
        Assert.Equal(payment.Id, result.Value.SurveyPaymentId);
        Assert.Equal(SurveyOrderStatus.ReadyForPaidService, order.Status);
    }

    [Theory]
    [InlineData("CALLBACK", 0, 15000, false)]
    [InlineData("CALLBACK", 20, 11000, false)]
    [InlineData("ZERO", 0, 0, false)]
    [InlineData("ZERO", 20, 0, false)]
    [InlineData("CALLBACK", 20, 20600, true)]
    [InlineData("ZERO", 20, 0, true)]
    public async Task PostFlightSettlementCompletesAndStagesUnlockOnlyOnce(string route, decimal discount, decimal balance, bool components)
    {
        var order = SurveyOrder.Create("POST-FLIGHT", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            false, null, "v2.6", "TEST", Start, 5000m, discount);
        if (components)
            order.EnablePostFlightSettlement(SurveyServiceType.PlantHealth, Guid.NewGuid(), 2500m, 1000m, 1500m);
        else
            order.EnablePostFlightSettlement(SurveyServiceType.PlantHealth, Guid.NewGuid(), 1000m);
        order.RecordFollowUpDepositConfirmed(Guid.NewGuid(), 5000m, Start.AddHours(1));
        var map = Guid.NewGuid();
        var count = ConfirmedSurveyPoleCount.Create(route == "ZERO" ? 5 : 20);
        order.VerifyBoundaryScopeAndCurrentInventory(Guid.NewGuid(), map, count, Actor, Start.AddHours(2));
        order.MarkPaidAppointmentConfirmed(Start.AddHours(2));
        order.StartPaidService(Start.AddHours(3));
        order.MarkAnalysisReady(Start.AddHours(3));
        order.RecordReviewedServicePublication(Start.AddHours(4));
        if (components)
            order.ConfirmComboComponentPricing(map, route == "ZERO" ? 3 : 20, route == "ZERO" ? 1 : 8,
                SurveyPoleCountSource.CurrentPublishedInventory, "independent map and Health counts", Actor, Start.AddHours(4));
        else order.ConfirmPoleCountAndPricing(map, count, SurveyPoleCountSource.CurrentPublishedInventory,
            "Reviewed after flight", order.BookedServicePriceId!.Value, PricePerPole.Create(1000m), CurrencyCode.Vnd, Actor, Start.AddHours(4));
        Assert.Equal(discount, order.ComboDiscountPercentage);
        Assert.Equal(balance, order.RemainingAmount);
        var payment = route == "ZERO" ? null : NewPayment(order, balance, PaymentPurpose.FinalBalance);
        var repository = new Repository(order, payment);
        var outbox = new Outbox();
        if (route == "ZERO")
        {
            var result = await new InitiateSurveyPaymentCommandHandler(new UnitOfWork(), repository, outbox,
                new UnusedGateway(), new Audit(), new Context(), new Clock()).Handle(
                    new InitiateSurveyPaymentCommand(order.Id, order.Version), default);
            Assert.True(result.IsSuccess);
        }
        else
        {
            var handler = new ProcessSurveyPaymentEventCommandHandler(new UnitOfWork(), repository, outbox, new Context());
            using var payload = JsonDocument.Parse("{}");
            var command = new ProcessSurveyPaymentEventCommand("sepay", "REFERENCE", "POST-FLIGHT-EVENT",
                "payment.succeeded", balance, "VND", Start.AddHours(9), Start.AddHours(10), payload);
            Assert.True((await handler.Handle(command, default)).IsSuccess);
            Assert.True((await handler.Handle(command, default)).Value.Duplicate);
        }
        Assert.Equal(SurveyOrderStatus.Completed, order.Status);
        Assert.Equal(1, outbox.UnlockCalls);
    }

    [Fact]
    public async Task V3DepositSatisfactionSendsDepositEmailOnceAndSkipsUnallocatedOverpayment()
    {
        var tenantId = Guid.NewGuid();
        var farmId = Guid.NewGuid();
        var policyVersionId = Guid.NewGuid();
        var depositPolicyId = Guid.NewGuid();
        var snapshot = new ResolvedSurveyCommercialSnapshot(
            BusinessPolicyVersionId: policyVersionId,
            PolicyFingerprint: "deposit-email-test",
            SurveyServiceRevisionId: Guid.NewGuid(),
            SurveyServiceRevisionVersion: 1,
            ServiceCode: "MAP",
            MapsPoles: true,
            ScreensDisease: false,
            PriceVersionId: Guid.NewGuid(),
            PriceVersionNumber: 1,
            PricePerPole: 10_000m,
            Currency: "VND",
            DepositPolicyId: depositPolicyId,
            DepositVersionNumber: 1,
            DepositAmount: 100_000m,
            ClaimPolicyId: Guid.NewGuid(),
            ClaimPolicyVersionNumber: 1,
            ClaimWindowDays: 7,
            ClaimTimeZoneId: "Asia/Ho_Chi_Minh",
            ExcludeNoticeDate: false,
            CancellationPolicyId: Guid.NewGuid(),
            CancellationPolicyVersionNumber: 1,
            RefundableBeforeCapture: true,
            RetainDepositAfterCapture: true,
            AllowedFreeNoShowReschedules: 1,
            OwnerCancellationCutoffHours: 24,
            EvaluatedAt: Start);
        var order = SurveyOrder.CreateV3CaptureOrder(
            "ORD-V3-DEP-01",
            tenantId,
            farmId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            snapshot,
            requiresBaselineMapping: true,
            createdAt: Start);
        var obligation = SurveyDepositObligation.Create(
            Guid.NewGuid(),
            order.Id,
            tenantId,
            farmId,
            policyVersionId,
            depositPolicyId,
            100_000m,
            "VND",
            Start);
        order.BindDepositObligation(obligation.Id);
        order.TransitionToAwaitingDepositV3(Start.AddHours(1));

        var payment = NewPayment(order, 100_000m, PaymentPurpose.OrderDeposit, obligation.Id);
        var repository = new Repository(order, payment, obligation);
        var outbox = new Outbox();
        var resolver = new StaticEmailResolver(new SurveyCustomerEmailContext(
            Email: "khach@example.com",
            DisplayName: "Nguyễn Văn A",
            OrderNumber: order.OrderNumber,
            FarmName: "Nông trại Đắk Lắk",
            ServiceName: "Lập bản đồ vườn",
            TenantId: tenantId));
        var handler = new ProcessSurveyPaymentEventCommandHandler(
            new UnitOfWork(), repository, outbox, new Context(), resolver);

        using var payload = JsonDocument.Parse("{}");

        // 1) Partial deposit receipt: must NOT send deposit-paid email yet
        var partial = await handler.Handle(new ProcessSurveyPaymentEventCommand(
            "sepay", "REFERENCE", "DEP-EVT-1", "payment.succeeded",
            40_000m, "VND", Start.AddHours(2), Start.AddHours(2), payload, "TXN-1"), default);
        Assert.True(partial.IsSuccess);
        Assert.Equal("PARTIAL_RECEIPT_ALLOCATED", partial.Value.Disposition);
        Assert.Empty(outbox.Envelopes.OfType<IntegrationEventEnvelope<EmailNotificationRequestedV1>>());

        // 2) Final receipt completing obligation: must send exactly 1 email with total allocated deposit (100,000)
        var completed = await handler.Handle(new ProcessSurveyPaymentEventCommand(
            "sepay", "REFERENCE", "DEP-EVT-2", "payment.succeeded",
            60_000m, "VND", Start.AddHours(3), Start.AddHours(3), payload, "TXN-2"), default);
        Assert.True(completed.IsSuccess);
        Assert.Equal("DEPOSIT_OBLIGATION_SATISFIED", completed.Value.Disposition);
        var depositEmail = Assert.Single(
            outbox.Envelopes.OfType<IntegrationEventEnvelope<EmailNotificationRequestedV1>>());
        Assert.Equal(EmailTemplateKeys.SurveyDepositPaid, depositEmail.Payload.TemplateKey);
        Assert.Equal("100000", depositEmail.Payload.Variables[EmailTemplateVariableKeys.PaidAmount]);
        Assert.Equal("TXN-2", depositEmail.Payload.Variables[EmailTemplateVariableKeys.TransferReference]);

        // 3) Extra unallocated overpayment receipt: must NOT send a duplicate deposit-paid email
        var extra = await handler.Handle(new ProcessSurveyPaymentEventCommand(
            "sepay", "REFERENCE", "DEP-EVT-3", "payment.succeeded",
            50_000m, "VND", Start.AddHours(4), Start.AddHours(4), payload, "TXN-3"), default);
        Assert.True(extra.IsSuccess);
        Assert.Equal("RECEIPT_UNALLOCATED_OBLIGATION_SATISFIED", extra.Value.Disposition);
        Assert.Single(outbox.Envelopes.OfType<IntegrationEventEnvelope<EmailNotificationRequestedV1>>());
    }

    private static InitiateSurveyPaymentCommandHandler NewInitiationHandler(Repository repository) =>
        new(new UnitOfWork(), repository, new Outbox(), new UnusedGateway(), new Audit(), new Context(), new Clock());

    private static SurveyOrder NewOrder(bool baseline) => SurveyOrder.Create(
        "REGRESSION", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        baseline, null, "v1", "Test", Start, 500000m, 20m);

    private static SurveyOrder PricedOrder(int poles, bool payDeposit)
    {
        var order = NewOrder(false);
        if (payDeposit) order.RecordFollowUpDepositConfirmed(Guid.NewGuid(), 500000m, Start.AddHours(1));
        var map = Guid.NewGuid();
        var count = ConfirmedSurveyPoleCount.Create(poles);
        order.VerifyBoundaryScopeAndCurrentInventory(Guid.NewGuid(), map, count, Actor, Start.AddHours(2));
        order.ConfirmPoleCountAndPricing(map, count, SurveyPoleCountSource.CurrentPublishedInventory,
            "Verified", Guid.NewGuid(), PricePerPole.Create(2500m), CurrencyCode.Vnd, Actor, Start.AddHours(3));
        order.MarkPaidAppointmentConfirmed(Start.AddHours(4));
        return order;
    }

    private static SurveyPayment NewPayment(
        SurveyOrder order,
        decimal amount,
        PaymentPurpose purpose,
        Guid? depositObligationId = null)
    {
        var payment = SurveyPayment.Create(order.Id, Money.Create(amount, CurrencyCode.Vnd), "sepay",
            Start.AddHours(5), purpose, depositObligationId);
        payment.StartProcessing("REFERENCE", Start.AddHours(5));
        return payment;
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Start.AddHours(10);
    }

    private sealed class Context : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId => Actor;
        public Guid CorrelationId { get; } = Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => default;
    }

    private sealed class UnitOfWork : ISurveyPaymentProcessingUnitOfWork
    {
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) => operation(cancellationToken);
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void AddAuditLog(AuditLog auditLog) { }
    }

    private sealed class Outbox : ISurveyPaymentProcessingOutbox
    {
        public int UnlockCalls { get; private set; }
        public List<object> Envelopes { get; } = [];
        public Task AddPostFlightUnlockAsync(SurveyOrder order, Guid correlationId, CancellationToken cancellationToken = default)
        {
            if (order.PostFlightSettlement && order.Status == SurveyOrderStatus.Completed) UnlockCalls++;
            return Task.CompletedTask;
        }
        public void Add<T>(IntegrationEventEnvelope<T> envelope, string? partitionKey = null) =>
            Envelopes.Add(envelope);
    }

    private sealed class StaticEmailResolver(SurveyCustomerEmailContext? context) : ISurveyCustomerEmailRecipientResolver
    {
        public Task<SurveyCustomerEmailContext?> ResolveForOrderAsync(
            Guid orderId,
            DbTransaction? transaction = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(context);

        public Task<SurveyCustomerEmailContext?> ResolveForQualityRefundAsync(
            Guid refundCaseId,
            DbTransaction? transaction = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(context);
    }

    private sealed class UnusedGateway : ISurveyPaymentGateway
    {
        public string Provider => "sepay";
        public Task<Result<PaymentSessionResult>> CreateSessionAsync(CreatePaymentSession request,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Checkout must not be called in this scenario.");
    }

    private sealed class Audit : IAuditWriter
    {
        public void AddUserAction(IAuditLogSink sink, Guid tenantId, Guid? farmId, Guid actorId,
            Guid correlationId, string entityType, Guid entityId, string action,
            JsonDocument? oldData, JsonDocument? newData, DateTimeOffset createdAt) { }
        public void AddSystemAdminAction(IAuditLogSink sink, Guid actorId, Guid correlationId,
            string entityType, Guid entityId, string action, JsonDocument? oldData,
            JsonDocument? newData, DateTimeOffset createdAt) { }
    }

    private sealed class Repository(
        SurveyOrder order,
        SurveyPayment? payment,
        SurveyDepositObligation? depositObligation = null) : ISurveyPaymentProcessingRepository
    {
        private readonly HashSet<string> _processedEvents = [];

        public Task<Result<SurveyPaymentReconciliationState>> GetForReconciliationAsync(Guid paymentId,
            CancellationToken cancellationToken = default) => Task.FromResult(Result.Success(
                new SurveyPaymentReconciliationState(order, payment!)));
        public Task<Result<SurveyPaymentOwnerState>> GetForOwnerInitiationAsync(Guid surveyOrderId,
            Guid actorUserId, DateTimeOffset evaluatedAt, PaymentPurpose purpose = PaymentPurpose.FinalBalance,
            CancellationToken cancellationToken = default) => Task.FromResult(Result.Success(
                new SurveyPaymentOwnerState(order, Guid.NewGuid(), payment, depositObligation)));
        public Task<Result<IReadOnlyList<SurveyPayment>>> GetOwnerPaymentHistoryAsync(Guid surveyOrderId,
            Guid actorUserId, ContractScope? requiredScope = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<IReadOnlyList<SurveyPayment>>> GetSystemAdminPaymentHistoryAsync(Guid surveyOrderId,
            ContractScope? requiredScope = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Result<SurveyPaymentEventState>> GetForProviderEventAsync(string provider,
            string providerReference, string deduplicationKey, string? providerTransactionId = null,
            (decimal Amount, string Currency)? receivedMoney = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Success(new SurveyPaymentEventState(
                order,
                payment!,
                _processedEvents.Contains(deduplicationKey),
                depositObligation,
                null)));
        public void AddPayment(SurveyPayment value) => throw new NotSupportedException();
        public void AddEvent(PaymentEvent value) => _processedEvents.Add(value.DeduplicationKey);
        public void AddFundingReceipt(SurveyFundingReceipt value) { }
        public void AddFundingAllocation(SurveyFundingAllocation value) { }
        public void AddFundingReversal(SurveyFundingReversal value) => throw new NotSupportedException();
        public void AddRefundObligation(SurveyRefundObligation value) => throw new NotSupportedException();
    }
}
