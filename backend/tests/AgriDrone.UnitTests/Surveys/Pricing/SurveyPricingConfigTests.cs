using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.Extensions.Options;
using Xunit;

namespace AgriDrone.UnitTests.Surveys.Pricing;

public sealed class SurveyPricingConfigTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateStoresMergedTravelRateAndComputesRawImageRetentionDays()
    {
        var config = BuildConfig(version: 1, predecessorId: null, healthDays: 7, mapDays: 14);

        Assert.Equal(10_000m, config.TravelRatePerKm);
        Assert.Equal(14, config.RawImageRetentionDays);
        Assert.Equal("VND", config.Currency);
        Assert.Null(config.EffectiveTo);
    }

    [Fact]
    public void CloseAtSetsEffectiveToAndRejectsDoubleClose()
    {
        var config = BuildConfig(version: 1, predecessorId: null);
        var closeAt = BaseTime.AddHours(2);

        config.CloseAt(closeAt);
        Assert.Equal(closeAt, config.EffectiveTo);

        Assert.Throws<SurveyDomainException>(() => config.CloseAt(closeAt.AddMinutes(5)));
    }

    [Fact]
    public async Task GetSectionQueriesReturnDefaultConfigWhenDatabaseEmpty()
    {
        var repo = new InMemoryPricingConfigRepository();
        var handler = new GetSurveyPricingConfigQueryHandler(
            repo,
            Options.Create(new SurveyPricingEstimateOptions()));

        var full = await handler.Handle(new GetSurveyPricingConfigQuery(), CancellationToken.None);
        var service = await handler.Handle(new GetServicePricingConfigQuery(), CancellationToken.None);
        var travel = await handler.Handle(new GetTravelPricingConfigQuery(), CancellationToken.None);
        var windows = await handler.Handle(new GetOperationalWindowsConfigQuery(), CancellationToken.None);
        var costs = await handler.Handle(new GetOperatingCostsConfigQuery(), CancellationToken.None);

        Assert.True(full.IsSuccess);
        Assert.Equal("DEFAULT_CONFIG", full.Value.Source);
        Assert.Equal(0, full.Value.VersionNumber);

        Assert.Equal(8_500m, service.Value.PricePerPole);
        Assert.Equal(10_000m, travel.Value.TravelRatePerKm);
        Assert.Equal(7, windows.Value.HealthClaimWindowDays);
        Assert.Equal(7, windows.Value.MapClaimWindowDays);
        Assert.Equal(7, windows.Value.RawImageRetentionDays);
        Assert.Equal(1_940_000m, costs.Value.MonthlyFixedCost);
    }

    [Fact]
    public void ClaimPolicyCalculateExclusiveDeadlineHonorsDynamicAdminOverrideDays()
    {
        var policy = ClaimPolicy.Create(
            id: Guid.CreateVersion7(),
            versionNumber: 1,
            predecessorVersionId: null,
            calendarWindowDays: 7,
            timeZoneId: "Asia/Ho_Chi_Minh",
            excludeNoticeDate: true,
            effectiveFrom: BaseTime,
            effectiveTo: null,
            createdBy: Guid.CreateVersion7(),
            createdAt: BaseTime,
            reasonCode: "SEED",
            evidenceReference: null);

        var noticeUtc = new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero); // 10:00 VN on Dec 10
        var defaultDeadline = policy.CalculateExclusiveDeadline(noticeUtc);
        var overrideDeadline = policy.CalculateExclusiveDeadline(noticeUtc, overrideWindowDays: 10);

        Assert.Equal(defaultDeadline.AddDays(3), overrideDeadline);
    }

    [Fact]
    public async Task GetQueryReturnsDatabaseConfigWhenActiveVersionExists()
    {
        var repo = new InMemoryPricingConfigRepository();
        var active = BuildConfig(version: 1, predecessorId: null, pricePerPole: 9_000m, healthDays: 10, mapDays: 21);
        repo.Add(active);

        var handler = new GetSurveyPricingConfigQueryHandler(
            repo,
            Options.Create(new SurveyPricingEstimateOptions()));

        var result = await handler.Handle(new GetSurveyPricingConfigQuery(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("DATABASE", result.Value.Source);
        Assert.Equal(1, result.Value.VersionNumber);
        Assert.Equal(9_000m, result.Value.PricePerPole);
        Assert.Equal(21, result.Value.RawImageRetentionDays);
    }

    [Fact]
    public async Task UpdatingEachSectionPreservesOtherSectionsAndChainsVersions()
    {
        var repo = new InMemoryPricingConfigRepository();
        var uow = new StubSurveysUnitOfWork();
        var audit = new StubAuditWriter();
        var exec = new StubExecutionContext(Guid.CreateVersion7());
        var clock = new FixedTimeProvider(BaseTime);

        var handler = new UpdateSurveyPricingConfigSectionCommandHandler(
            repo,
            uow,
            audit,
            exec,
            Options.Create(new SurveyPricingEstimateOptions()),
            clock);

        // API 1: Service pricing
        var v1 = await handler.Handle(
            new UpdateServicePricingConfigCommand(
                PricePerPole: 9_000m,
                MinTripFeeMap: 2_300_000m,
                MinTripFeeCombo: 4_600_000m,
                DepositRateOnFloor: 0.30m,
                ExpectedLatestVersion: 0,
                ReasonCode: "UPDATE_SERVICE_PRICE",
                EvidenceReference: "v1"),
            CancellationToken.None);
        Assert.True(v1.IsSuccess);
        Assert.Equal(1, v1.Value.VersionNumber);
        Assert.Equal(9_000m, v1.Value.PricePerPole);

        // API 2: Travel pricing
        clock.Advance(TimeSpan.FromHours(1));
        var v2 = await handler.Handle(
            new UpdateTravelPricingConfigCommand(
                HubLatitude: 10.7769,
                HubLongitude: 106.7009,
                FreeRadiusKm: 25m,
                TravelRatePerKm: 12_000m,
                LongDistanceThresholdKm: 150m,
                LongDistanceSurcharge: 450_000m,
                MaxServiceRadiusKm: 400m,
                ExpectedLatestVersion: 1,
                ReasonCode: "UPDATE_TRAVEL",
                EvidenceReference: "v2"),
            CancellationToken.None);
        Assert.True(v2.IsSuccess);
        Assert.Equal(2, v2.Value.VersionNumber);
        Assert.Equal(12_000m, v2.Value.TravelRatePerKm);

        // API 3: Operational windows
        clock.Advance(TimeSpan.FromHours(1));
        var v3 = await handler.Handle(
            new UpdateOperationalWindowsConfigCommand(
                CancellationCutoffHours: 36,
                HealthClaimWindowDays: 5,
                MapClaimWindowDays: 10,
                ReflightScheduleWindowDays: 5,
                ExpectedLatestVersion: 2,
                ReasonCode: "UPDATE_WINDOWS",
                EvidenceReference: "v3"),
            CancellationToken.None);
        Assert.True(v3.IsSuccess);
        Assert.Equal(3, v3.Value.VersionNumber);
        Assert.Equal(10, v3.Value.RawImageRetentionDays);

        // API 4: Operating costs
        clock.Advance(TimeSpan.FromHours(1));
        var v4 = await handler.Handle(
            new UpdateOperatingCostsConfigCommand(
                ManagerCommissionRate: 0.12m,
                LocalCarFuelAllowance: 180_000m,
                MonthlyFixedCost: 2_100_000m,
                ReflightReservePerFlight: 35_000m,
                ExpectedLatestVersion: 3,
                ReasonCode: "UPDATE_COSTS",
                EvidenceReference: "v4"),
            CancellationToken.None);
        Assert.True(v4.IsSuccess);
        Assert.Equal(4, v4.Value.VersionNumber);
        Assert.Equal(2_100_000m, v4.Value.MonthlyFixedCost);

        // Verify all 4 sections are preserved on latest version & audit trail recorded
        var latest = await repo.GetLatestAsync(CancellationToken.None);
        Assert.NotNull(latest);
        Assert.Equal(9_000m, latest.PricePerPole);
        Assert.Equal(12_000m, latest.TravelRatePerKm);
        Assert.Equal(36, latest.CancellationCutoffHours);
        Assert.Equal(10, latest.RawImageRetentionDays);
        Assert.Equal(2_100_000m, latest.MonthlyFixedCost);
        Assert.Equal(SurveyPricingConfig.SectionOperatingCosts, latest.ChangedSection);
        Assert.Equal(4, audit.Actions.Count);
        Assert.Equal(
            [
                "UPDATE_SURVEY_SERVICE_PRICING_CONFIG",
                "UPDATE_SURVEY_TRAVEL_CONFIG",
                "UPDATE_SURVEY_OPERATIONAL_WINDOWS_CONFIG",
                "UPDATE_SURVEY_OPERATING_COSTS_CONFIG"
            ],
            audit.Actions);

        // Verify C2: Section GET returns THAT section's latest audit metadata (not global latest)
        var actorLookup = new StubActorLookup(exec.ActorId!.Value, "Nguyen Admin");
        var getHandler = new GetSurveyPricingConfigQueryHandler(
            repo,
            Options.Create(new SurveyPricingEstimateOptions()),
            actorLookup);

        var serviceSection = await getHandler.Handle(new GetServicePricingConfigQuery(), CancellationToken.None);
        Assert.Equal(4, serviceSection.Value.VersionNumber);
        Assert.Equal("UPDATE_SERVICE_PRICE", serviceSection.Value.ReasonCode);

        var travelSection = await getHandler.Handle(new GetTravelPricingConfigQuery(), CancellationToken.None);
        Assert.Equal(4, travelSection.Value.VersionNumber);
        Assert.Equal("UPDATE_TRAVEL", travelSection.Value.ReasonCode);

        // Verify C3: History includes ChangedSection and CreatedByName
        var historyHandler = new GetSurveyPricingConfigHistoryQueryHandler(repo, actorLookup);
        var historyResult = await historyHandler.Handle(new GetSurveyPricingConfigHistoryQuery(10), CancellationToken.None);
        Assert.Equal(4, historyResult.Value.Count);
        Assert.Equal(SurveyPricingConfig.SectionOperatingCosts, historyResult.Value[0].ChangedSection);
        Assert.Equal("Nguyen Admin", historyResult.Value[0].CreatedByName);
        Assert.Equal(SurveyPricingConfig.SectionServicePricing, historyResult.Value[3].ChangedSection);

        var history = await repo.GetHistoryAsync(10, CancellationToken.None);
        Assert.Equal(4, history.Count);
        Assert.Null(history[0].EffectiveTo);
        Assert.Equal(history[0].EffectiveFrom, history[1].EffectiveTo);
        Assert.Equal(history[1].Id, history[0].PredecessorVersionId);
    }

    [Fact]
    public void InvoiceRevisionCalculateTotalAppliesMinimumTripFeeAndTravelFee()
    {
        // Small farm (100 poles MAP): 100 * 8,500 = 850,000 < floor 2,260,000 -> 2,260,000 + 400,000 = 2,660,000
        var smallMap = SurveyInvoiceRevision.CalculateTotal(
            mappingPoleCount: 100,
            pricePerPole: 8_500m,
            comboPricing: null,
            minimumTripFee: 2_260_000m,
            travelFee: 400_000m);
        Assert.True(smallMap.IsSuccess);
        Assert.Equal(2_660_000m, smallMap.Value);

        // Larger farm (300 poles COMBO): 300 * 8,500 + 300 * 8,500 = 5,100,000 > floor 4,520,000 -> 5,100,000 + 400,000 = 5,500,000
        var combo300 = SurveyInvoiceRevision.CalculateTotal(
            mappingPoleCount: 300,
            pricePerPole: 17_000m,
            comboPricing: new ComboInvoicePricing(300, 8_500m, 8_500m),
            minimumTripFee: 4_520_000m,
            travelFee: 400_000m);
        Assert.True(combo300.IsSuccess);
        Assert.Equal(5_500_000m, combo300.Value);
    }

    [Fact]
    public void CancellationSettlementRefundsTravelFeeAndRetains30PercentFloorBeforeCutoff()
    {
        // COMBO 60 km: deposit = 1,356,000 (30% floor) + 400,000 (travel T) = 1,756,000
        var breakdown = CancellationSettlementCalculator.Calculate(
            CancellationDecisionKind.CustomerBeforeCapture,
            availableRefundCap: 1_756_000m,
            pinnedDepositAmount: 1_756_000m,
            depositServicePart: 1_356_000m,
            policyOperationalPostponementRefundable: true);

        Assert.Equal(1_356_000m, breakdown.RetainedAmount);
        Assert.Equal(400_000m, breakdown.RefundAmount);
        Assert.True(breakdown.AllowRefundBeforeCaptureOverride);
    }

    [Fact]
    public void CancellationSettlementRetainsFullDepositAfterCutoffOrViolationAndRefundsFullOnServiceFailure()
    {
        var violation = CancellationSettlementCalculator.Calculate(
            CancellationDecisionKind.CustomerViolation,
            availableRefundCap: 1_756_000m,
            pinnedDepositAmount: 1_756_000m,
            depositServicePart: 1_356_000m,
            policyOperationalPostponementRefundable: true);

        Assert.Equal(1_756_000m, violation.RetainedAmount);
        Assert.Equal(0m, violation.RefundAmount);

        var serviceFailure = CancellationSettlementCalculator.Calculate(
            CancellationDecisionKind.ServiceFailure,
            availableRefundCap: 1_756_000m,
            pinnedDepositAmount: 1_756_000m,
            depositServicePart: 1_356_000m,
            policyOperationalPostponementRefundable: true);

        Assert.Equal(0m, serviceFailure.RetainedAmount);
        Assert.Equal(1_756_000m, serviceFailure.RefundAmount);
        Assert.True(serviceFailure.AllowServiceFailureRefundOverride);

        // Legacy order without DepositServicePart keeps full retention
        var legacy = CancellationSettlementCalculator.Calculate(
            CancellationDecisionKind.CustomerBeforeCapture,
            availableRefundCap: 500_000m,
            pinnedDepositAmount: 500_000m,
            depositServicePart: null,
            policyOperationalPostponementRefundable: false);

        Assert.Equal(500_000m, legacy.RetainedAmount);
        Assert.Equal(0m, legacy.RefundAmount);
    }

    [Fact]
    public async Task UpdateCommandReturnsFailureWhenExpectedVersionMismatches()
    {
        var repo = new InMemoryPricingConfigRepository();
        repo.Add(BuildConfig(version: 1, predecessorId: null));

        var handler = new UpdateSurveyPricingConfigSectionCommandHandler(
            repo,
            new StubSurveysUnitOfWork(),
            new StubAuditWriter(),
            new StubExecutionContext(Guid.CreateVersion7()),
            Options.Create(new SurveyPricingEstimateOptions()),
            new FixedTimeProvider(BaseTime.AddHours(1)));

        var result = await handler.Handle(
            new UpdateServicePricingConfigCommand(
                PricePerPole: 9_000m,
                MinTripFeeMap: 2_260_000m,
                MinTripFeeCombo: 4_520_000m,
                DepositRateOnFloor: 0.30m,
                ExpectedLatestVersion: 0,
                ReasonCode: "CONFLICT_TEST",
                EvidenceReference: null),
            CancellationToken.None);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task EstimateQueryUsesActiveDatabasePricingConfigOverFallbackOptions()
    {
        var repo = new InMemoryPricingConfigRepository();
        repo.Add(SurveyPricingConfig.Create(
            id: Guid.CreateVersion7(),
            versionNumber: 1,
            predecessorVersionId: null,
            hubLatitude: 10.7769,
            hubLongitude: 106.7009,
            pricePerPole: 85m,
            minTripFeeMap: 22_600m,
            minTripFeeCombo: 45_200m,
            freeRadiusKm: 20m,
            travelRatePerKm: 100m,
            longDistanceThresholdKm: 150m,
            longDistanceSurcharge: 4_000m,
            maxServiceRadiusKm: 400m,
            depositRateOnFloor: 0.30m,
            cancellationCutoffHours: 24,
            healthClaimWindowDays: 5,
            mapClaimWindowDays: 10,
            reflightScheduleWindowDays: 3,
            managerCommissionRate: 0.10m,
            localCarFuelAllowance: 1_500m,
            monthlyFixedCost: 19_400m,
            reflightReservePerFlight: 300m,
            effectiveFrom: BaseTime,
            createdBy: Guid.CreateVersion7(),
            createdAt: BaseTime,
            reasonCode: "DEMO_SCALE_1_100"));

        var handler = new EstimateSurveyPricingV3QueryHandler(
            new StubDrivingDistanceService(60m),
            repo,
            Options.Create(new SurveyPricingEstimateOptions()));

        var result = await handler.Handle(
            new EstimateSurveyPricingV3Query(
                SurveyPricingPackageKind.Combo,
                DestinationLatitude: 10.95,
                DestinationLongitude: 106.95,
                EstimatedPoleCount: 300),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(51_000m, result.Value.EstimatedServiceFee);
        Assert.Equal(4_000m, result.Value.TravelFee);
        Assert.Equal(17_560m, result.Value.DepositAmount);
        Assert.Equal(55_000m, result.Value.EstimatedTotalInvoice);
    }

    private static SurveyPricingConfig BuildConfig(
        int version,
        Guid? predecessorId,
        decimal pricePerPole = 8_500m,
        int healthDays = 7,
        int mapDays = 14) =>
        SurveyPricingConfig.Create(
            id: Guid.CreateVersion7(),
            versionNumber: version,
            predecessorVersionId: predecessorId,
            hubLatitude: 10.7769,
            hubLongitude: 106.7009,
            pricePerPole: pricePerPole,
            minTripFeeMap: 2_260_000m,
            minTripFeeCombo: 4_520_000m,
            freeRadiusKm: 20m,
            travelRatePerKm: 10_000m,
            longDistanceThresholdKm: 150m,
            longDistanceSurcharge: 400_000m,
            maxServiceRadiusKm: 400m,
            depositRateOnFloor: 0.30m,
            cancellationCutoffHours: 24,
            healthClaimWindowDays: healthDays,
            mapClaimWindowDays: mapDays,
            reflightScheduleWindowDays: 3,
            managerCommissionRate: 0.10m,
            localCarFuelAllowance: 150_000m,
            monthlyFixedCost: 1_940_000m,
            reflightReservePerFlight: 30_000m,
            effectiveFrom: BaseTime,
            createdBy: Guid.CreateVersion7(),
            createdAt: BaseTime,
            reasonCode: "INITIAL_CONFIG");

    private sealed class InMemoryPricingConfigRepository : ISurveyPricingConfigRepository
    {
        private readonly List<SurveyPricingConfig> _items = [];

        public Task<SurveyPricingConfig?> GetLatestAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.OrderByDescending(x => x.VersionNumber).FirstOrDefault());

        public Task<SurveyPricingConfig?> GetLatestBySectionAsync(string changedSection, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items
                .Where(x => x.ChangedSection == changedSection || x.ChangedSection == SurveyPricingConfig.SectionAll)
                .OrderByDescending(x => x.VersionNumber)
                .FirstOrDefault());

        public Task<IReadOnlyList<SurveyPricingConfig>> GetHistoryAsync(int limit = 20, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<SurveyPricingConfig> rows = _items
                .OrderByDescending(x => x.VersionNumber)
                .Take(Math.Clamp(limit, 1, 100))
                .ToArray();
            return Task.FromResult(rows);
        }

        public void Add(SurveyPricingConfig config) => _items.Add(config);
    }

    private sealed class StubSurveysUnitOfWork : ISurveysUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        public void AddAuditLog(AuditLog auditLog) { }

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken = default) => operation(cancellationToken);
    }

    private sealed class StubAuditWriter : IAuditWriter
    {
        public List<string> Actions { get; } = [];

        public void AddUserAction(
            IAuditLogSink sink,
            Guid tenantId,
            Guid? farmId,
            Guid actorId,
            Guid correlationId,
            string entityType,
            Guid entityId,
            string action,
            JsonDocument? oldData,
            JsonDocument? newData,
            DateTimeOffset createdAt)
        {
        }

        public void AddSystemAdminAction(
            IAuditLogSink sink,
            Guid actorId,
            Guid correlationId,
            string entityType,
            Guid entityId,
            string action,
            JsonDocument? oldData,
            JsonDocument? newData,
            DateTimeOffset createdAt)
        {
            Actions.Add(action);
        }
    }

    private sealed class StubExecutionContext(Guid actorId) : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId => actorId;
        public Guid CorrelationId { get; } = Guid.CreateVersion7();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }

    private sealed class FixedTimeProvider(DateTimeOffset current) : TimeProvider
    {
        private DateTimeOffset _current = current;

        public void Advance(TimeSpan delta) => _current = _current.Add(delta);

        public override DateTimeOffset GetUtcNow() => _current;
    }

    private sealed class StubDrivingDistanceService(decimal distanceKm) : IDrivingDistanceService
    {
        public Task<DrivingDistanceResult> CalculateCarDistanceKmAsync(
            double originLatitude,
            double originLongitude,
            double destinationLatitude,
            double destinationLongitude,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DrivingDistanceResult(distanceKm, "GEOAPIFY", 60));
    }

    private sealed class StubActorLookup(Guid actorId, string name) : ISurveyPricingConfigActorLookup
    {
        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
            IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<Guid, string> dict = userIds.Contains(actorId)
                ? new Dictionary<Guid, string> { [actorId] = name }
                : new Dictionary<Guid, string>();
            return Task.FromResult(dict);
        }
    }
}
