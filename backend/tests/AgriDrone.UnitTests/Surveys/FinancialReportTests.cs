using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Reports;
using AgriDrone.Modules.Surveys.Infrastructure.Queries;
using Xunit;

namespace AgriDrone.UnitTests.Surveys;

public sealed class FinancialReportTests
{
    private static readonly Guid OrderId = Guid.Parse("6632dd80-937b-4bee-8a23-a6f26b95866f");
    private static readonly DateTimeOffset Coverage = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void MonthUsesVietnamBoundaryAndExclusiveEnd()
    {
        var period = FinancialReportPeriod.Create(2026, 11);
        Assert.Equal(17, period.StartUtc.Hour);
        Assert.Equal(31, period.StartUtc.Day);
        Assert.True(period.Contains(period.StartUtc));
        Assert.False(period.Contains(period.EndUtc));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void InvalidMonthIsRejected(int month) => Assert.Throws<ArgumentOutOfRangeException>(() => FinancialReportPeriod.Create(2026, month));

    [Fact]
    public void OverpaymentRefundReducesNetCashWithoutReducingServiceRevenue()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "original_service_publication", new { amount = 60000, published_at = "2026-11-04T00:00:00Z" }));
        rows.Add(Row(4, "survey_funding_receipts", new { amount = 100000, received_at = "2026-11-02T00:00:00Z" }));
        rows.Add(Row(5, "survey_refund_obligations", new { amount = 40000, completed_at = "2026-11-05T00:00:00Z", origin_kind = "OVERPAYMENT" }));
        var line = Calculate(rows);
        Assert.Equal(60000m, line.PublishedServiceValue - line.ServiceRefunds);
        Assert.Equal(60000m, line.NetRevenue);
        Assert.Equal(40000m, line.OverpaymentRefunds);
        Assert.Equal(0m, line.CompletedRefunds);
        Assert.Equal(60000m, line.CashReceipts - line.CashRefunds);
        Assert.Equal(0m, line.FundingReversals);
        Assert.Equal(0m, line.RefundableExcess);
        Assert.Equal(0m, line.RefundPayable);
    }

    [Fact]
    public void ComplaintRefundFromEarlierSaleCanMakeRevenueNegative()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "original_service_publication", new { amount = 60000, published_at = "2026-10-04T00:00:00Z" }));
        rows.Add(Row(4, "survey_refund_obligations", new { amount = 20000, completed_at = "2026-11-05T00:00:00Z", origin_kind = "COMPLAINT_REFUND" }));
        var line = Calculate(rows);
        Assert.Equal(-20000m, line.PublishedServiceValue - line.ServiceRefunds);
        Assert.Equal(0m, line.OutstandingBalance);
    }

    [Fact]
    public void CorrectedInvoiceDoesNotRewriteOriginalSale()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "original_service_publication", new { amount = 60000, published_at = "2026-11-04T00:00:00Z" }));
        rows.Add(Row(4, "survey_orders", new { order_number = "ORD-1", final_price = 80000, status = "COMPLETED", created_at = "2026-10-01T00:00:00Z" }));
        Assert.Equal(60000m, Calculate(rows).PublishedServiceValue);
    }

    [Fact]
    public void PublishedLegacyComboUsesOriginalInvoiceAndLockedService()
    {
        var rows = BaseRows();
        rows.RemoveAt(1);
        rows.Add(Row(3, "survey_orders", new { order_number = "ORD-1", booked_service_code = "COMBO",
            final_price = 80000, status = "COMPLETED", created_at = "2026-10-01T00:00:00Z" }));
        rows.Add(Row(4, "legacy_service_publication", new { amount = 60000, published_at = "2026-11-04T00:00:00Z" }));
        var line = Calculate(rows);

        Assert.Equal("COMBO", line.Service);
        Assert.True(line.PublishedInPeriod);
        Assert.Equal(60000m, line.PublishedServiceValue);
        Assert.Equal(0m, line.OutstandingBalance);
    }

    [Fact]
    public void UnpricedDepositIsHeldWithoutInventingReceivable()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_orders", new { order_number = "ORD-1", status = "AWAITING_PRICING", created_at = "2026-10-01T00:00:00Z" }));
        rows.Add(Row(4, "survey_funding_receipts", new { amount = 10000, deposit_obligation_id = OrderId, received_at = "2026-11-02T00:00:00Z" }));
        var line = Calculate(rows);
        Assert.Equal(10000m, line.DepositsHeld);
        Assert.Equal(0m, line.OutstandingBalance);
        Assert.True(line.Unpriced);
    }

    [Fact]
    public void PendingComplaintRefundCountsAsRefundPayableWithoutChangingCash()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "quality_refund_cases", new { approved_amount = 10000, status = "Approved" }));
        rows.Add(Row(4, "survey_refund_obligations", new { amount = 5000, status = "RESERVED", origin_kind = "OVERPAYMENT" }));
        var line = Calculate(rows);
        Assert.Equal(0m, line.CashRefunds);
        Assert.Equal(10000m, line.RefundPayable);
        Assert.Equal(5000m, line.RefundableExcess);
    }

    [Fact]
    public void OrderDepositPaymentAndReceiptAreNotCountedTwice()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_funding_receipts", new { amount = 10000, received_at = "2026-11-02T00:00:00Z" }));
        rows.Add(Row(4, "survey_payments", new { amount = 10000, confirmed_at = "2026-11-02T00:00:00Z", purpose = "OrderDeposit" }));
        Assert.Equal(10000m, Calculate(rows).CashReceipts);
    }

    [Fact]
    public void CancellationRetentionIsSeparateFromSalesAndHeldDeposits()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_orders", new { order_number = "ORD-1", final_price = 60000, status = "CANCELLED", created_at = "2026-10-01T00:00:00Z" }));
        rows.Add(Row(4, "survey_funding_receipts", new { amount = 10000, received_at = "2026-11-02T00:00:00Z" }));
        rows.Add(Row(5, "cancellation_retentions", new { amount = 10000, recorded_at = "2026-11-03T00:00:00Z" }));
        var line = Calculate(rows);
        Assert.Equal(10000m, line.CancellationRetention);
        Assert.Equal(0m, line.PublishedServiceValue);
        Assert.Equal(0m, line.DepositsHeld);
        Assert.Equal(0m, line.OutstandingBalance);
    }

    [Fact]
    public void PriorMonthDepositDoesNotBecomeThisMonthsCashReceipt()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_funding_receipts", new { amount = 10000, deposit_obligation_id = OrderId, received_at = "2026-10-02T00:00:00Z" }));
        var line = Calculate(rows);
        Assert.Equal(0m, line.CashReceipts);
        Assert.Equal(10000m, line.DepositsHeld);
        Assert.Equal(50000m, line.OutstandingBalance);
    }

    [Fact]
    public void FinalBalanceUsesActualReceiptInsteadOfCheckoutAmount()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_funding_receipts", new { amount = 70000, received_at = "2026-11-02T00:00:00Z" }));
        rows.Add(Row(4, "survey_payments", new { amount = 60000, confirmed_at = "2026-11-02T00:00:00Z", purpose = "FinalBalance" }));
        Assert.Equal(70000m, Calculate(rows).CashReceipts);
    }

    [Fact]
    public void ReceivedBalanceDoesNotIncreaseDepositsHeldBeforePublication()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_payments", new { amount = 10000, confirmed_at = "2026-11-02T00:00:00Z", purpose = "BaselineDeposit" }));
        rows.Add(Row(4, "survey_funding_receipts", new { amount = 50000, received_at = "2026-11-03T00:00:00Z" }));
        var line = Calculate(rows);

        Assert.Equal(60000m, line.CashReceipts);
        Assert.Equal(10000m, line.DepositsHeld);
        Assert.Equal(0m, line.OutstandingBalance);
    }

    [Theory]
    [InlineData(true, 15000, 25000, false)]
    [InlineData(false, 0, 40000, true)]
    public void DepositReversalCashAndCompletedRefundsAreReportedSeparately(
        bool receiptIsLinked,
        int expectedReversalCash,
        int expectedDepositsHeld,
        bool needsReconciliation)
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_funding_receipts", new
        {
            amount = 40000,
            deposit_obligation_id = OrderId,
            received_at = "2026-11-02T00:00:00Z"
        }));
        rows.Add(Row(4, "survey_payments", new
        {
            amount = 10000,
            confirmed_at = "2026-11-03T00:00:00Z",
            purpose = "FinalBalance",
            provider = "test",
            provider_reference = "balance"
        }));
        rows.Add(Row(5, "survey_funding_reversals", new
        {
            amount = receiptIsLinked ? 3000 : 0,
            cash_amount = 15000,
            funding_receipt_id = receiptIsLinked ? (Guid?)OrderId : null,
            occurred_at = "2026-11-05T00:00:00Z"
        }));
        rows.Add(Row(6, "survey_refund_obligations", new
        {
            amount = 5000,
            completed_at = "2026-11-06T00:00:00Z",
            origin_kind = "OVERPAYMENT"
        }));

        var line = Calculate(rows);

        Assert.Equal(5000m, line.OverpaymentRefunds);
        Assert.Equal(0m, line.CompletedRefunds);
        Assert.Equal((decimal)expectedReversalCash + 5000m, line.CashRefunds);
        Assert.Equal((decimal)expectedReversalCash, line.FundingReversals);
        Assert.Equal((decimal)expectedDepositsHeld, line.DepositsHeld);
        Assert.Equal(needsReconciliation, line.NeedsReconciliation);
    }

    [Fact]
    public void OldCompletedOrderWithoutOriginalPublicationNeedsReconciliation()
    {
        var rows = BaseRows();
        rows.Add(Row(3, "survey_orders", new { order_number = "ORD-1", final_price = 60000, status = "COMPLETED", created_at = "2025-10-01T00:00:00Z" }));
        var line = Calculate(rows);
        Assert.True(line.NeedsReconciliation);
        Assert.Equal(0m, line.PublishedServiceValue);
        Assert.Equal(0m, line.OutstandingBalance);
    }

    [Fact]
    public void OrderLineIncludesFarmMetadataAndUtcCreatedAt()
    {
        var rows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new
            {
                order_number = "SO-01a2185e7a4e7cde884eb01628e40c54",
                farm_name = "Vườn sầu riêng Bà Tư",
                farm_code = "F-001",
                final_price = 60500,
                status = "AWAITING_SETTLEMENT",
                created_at = "2026-11-01T10:00:00+07:00"
            }),
            Row(2, "order_commercial_snapshots", new { service_code = "COMBO" })
        };

        var line = Calculate(rows);

        Assert.Equal("Vườn sầu riêng Bà Tư", line.FarmName);
        Assert.Equal("F-001", line.FarmCode);
        Assert.Equal(
            DateTimeOffset.Parse("2026-11-01T03:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            line.OrderCreatedAt);
        Assert.Equal(TimeSpan.Zero, line.OrderCreatedAt!.Value.Offset);
    }

    [Fact]
    public void MissingFarmMetadataFallsBackSafelyWithoutBreakingReport()
    {
        var line = Calculate(BaseRows());

        Assert.Equal(string.Empty, line.FarmName);
        Assert.Null(line.FarmCode);
        Assert.Equal(
            DateTimeOffset.Parse("2026-10-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            line.OrderCreatedAt);
    }

    [Fact]
    public void ReportFingerprintReflectsFarmNameChanges()
    {
        var period = FinancialReportPeriod.Create(2026, 11);
        var lineA = Calculate(BaseRows()) with { FarmName = "Vườn A", FarmCode = "F-001" };
        var lineB = lineA with { FarmName = "Vườn B" };

        var reportA = new MonthlyFinancialReport(2026, 11, null, "BR-FIN-v3.2",
            period.StartUtc, period.EndUtc, period.EndUtc, Coverage, true, [lineA]);
        var reportB = reportA with { Lines = [lineB] };

        Assert.NotEqual(reportA.ReportFingerprint, reportB.ReportFingerprint);
    }

    [Fact]
    public void V3ComboOrderLineIncludesSplitRatesPolesAndSubtotalsWithoutDiscount()
    {
        var rows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new
            {
                order_number = "SO-V3-COMBO-01",
                scope = "V3",
                farm_name = "Vườn sầu riêng Bà Tư",
                farm_code = "F-001",
                service_name = "Combo bản đồ + khảo sát sức khỏe cây",
                invoice_verified_billable_pole_count = 480,
                invoice_plant_health_pole_count = 400,
                final_price = 2_240_000,
                status = "COMPLETED",
                created_at = "2026-11-01T03:00:00Z"
            }),
            Row(2, "order_commercial_snapshots", new
            {
                service_code = "COMBO",
                price_per_pole = 5000,
                mapping_price_per_pole = 3000,
                plant_health_price_per_pole = 2000
            }),
            Row(3, "original_service_publication", new { amount = 2_240_000, published_at = "2026-11-10T00:00:00Z" })
        };

        var line = Calculate(rows);

        Assert.False(line.IsLegacy);
        Assert.Equal("COMBO", line.Service);
        Assert.Equal("Combo bản đồ + khảo sát sức khỏe cây", line.ServiceName);
        Assert.Equal(5000m, line.PricePerPole);
        Assert.Equal(3000m, line.MappingPricePerPole);
        Assert.Equal(2000m, line.PlantHealthPricePerPole);
        Assert.Equal(480, line.MappingPoleCount);
        Assert.Equal(400, line.PlantHealthPoleCount);
        Assert.Equal(1_440_000m, line.MappingSubtotal);
        Assert.Equal(800_000m, line.PlantHealthSubtotal);
        Assert.Equal(line.PublishedServiceValue, line.MappingSubtotal + line.PlantHealthSubtotal);
    }

    [Fact]
    public void V3MapOrderLineKeepsComboComponentRatesAndSubtotalsNull()
    {
        var rows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new
            {
                order_number = "SO-V3-MAP-01",
                scope = "V3",
                service_name = "Chỉ bay bản đồ",
                verified_billable_pole_count = 300,
                final_price = 900_000,
                status = "AWAITING_SETTLEMENT",
                created_at = "2026-11-02T00:00:00Z"
            }),
            Row(2, "order_commercial_snapshots", new
            {
                service_code = "MAP",
                price_per_pole = 3000
            })
        };

        var line = Calculate(rows);

        Assert.False(line.IsLegacy);
        Assert.Equal("Chỉ bay bản đồ", line.ServiceName);
        Assert.Equal(3000m, line.PricePerPole);
        Assert.Equal(300, line.MappingPoleCount);
        Assert.Null(line.MappingPricePerPole);
        Assert.Null(line.PlantHealthPricePerPole);
        Assert.Null(line.PlantHealthPoleCount);
        Assert.Null(line.MappingSubtotal);
        Assert.Null(line.PlantHealthSubtotal);
    }

    [Fact]
    public void LegacyOrderSetsIsLegacyFlagAndSkipsV3PricingFields()
    {
        var rows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new
            {
                order_number = "SO-LEGACY-01",
                scope = "LEGACY",
                booked_service_code = "COMBO",
                final_price = 60_000,
                status = "COMPLETED",
                created_at = "2026-10-01T00:00:00Z"
            }),
            Row(2, "legacy_service_publication", new { amount = 60_000, published_at = "2026-11-04T00:00:00Z" })
        };

        var line = Calculate(rows);

        Assert.True(line.IsLegacy);
        Assert.Null(line.PricePerPole);
        Assert.Null(line.MappingPricePerPole);
        Assert.Null(line.PlantHealthPricePerPole);
        Assert.Null(line.MappingPoleCount);
        Assert.Null(line.PlantHealthPoleCount);
        Assert.Null(line.MappingSubtotal);
        Assert.Null(line.PlantHealthSubtotal);
    }

    [Fact]
    public void V3OrderLineExtractsTravelFeeAndDistanceFromInvoiceAndSnapshot()
    {
        var rows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new
            {
                order_number = "SO-V3-REMOTE-01",
                scope = "V3",
                invoice_verified_billable_pole_count = 300,
                invoice_plant_health_pole_count = 300,
                invoice_travel_fee = 400_000,
                final_price = 5_500_000,
                status = "COMPLETED",
                created_at = "2026-11-01T03:00:00Z"
            }),
            Row(2, "order_commercial_snapshots", new
            {
                service_code = "COMBO",
                price_per_pole = 17_000,
                mapping_price_per_pole = 8_500,
                plant_health_price_per_pole = 8_500,
                travel_fee = 400_000,
                distance_km = 60.0
            }),
            Row(3, "original_service_publication", new { amount = 5_500_000, published_at = "2026-11-10T00:00:00Z" })
        };

        var line = Calculate(rows);

        Assert.Equal(400_000m, line.TravelFee);
        Assert.Equal(60.0m, line.DistanceKm);
    }

    [Fact]
    public void OperatingCostsCalculatorComputesFixedCostCommissionTravelLocalFuelReflightAndNetProfit()
    {
        var period = FinancialReportPeriod.Create(2026, 11);
        var remoteCombo = new FinancialReportLine(
            Guid.CreateVersion7(), "SO-COMBO-REMOTE", "COMBO",
            PublishedServiceValue: 5_500_000m, ServiceRefunds: 0m, CashReceipts: 5_500_000m, CashRefunds: 0m,
            DepositsHeld: 0m, RefundableExcess: 0m, RefundPayable: 0m, CancellationRetention: 0m,
            OutstandingBalance: 0m, PendingPayments: 0m, PublishedInPeriod: true, Unpriced: false, NeedsReconciliation: false)
        {
            TravelFee = 400_000m,
            DistanceKm = 60m
        };
        var localMap = new FinancialReportLine(
            Guid.CreateVersion7(), "SO-MAP-LOCAL", "MAP",
            PublishedServiceValue: 2_550_000m, ServiceRefunds: 0m, CashReceipts: 2_550_000m, CashRefunds: 0m,
            DepositsHeld: 0m, RefundableExcess: 0m, RefundPayable: 0m, CancellationRetention: 0m,
            OutstandingBalance: 0m, PendingPayments: 0m, PublishedInPeriod: true, Unpriced: false, NeedsReconciliation: false)
        {
            TravelFee = 0m,
            DistanceKm = 18m
        };
        var cancelledWithRetention = new FinancialReportLine(
            Guid.CreateVersion7(), "SO-CANCEL-1", "MAP",
            PublishedServiceValue: 0m, ServiceRefunds: 0m, CashReceipts: 678_000m, CashRefunds: 0m,
            DepositsHeld: 0m, RefundableExcess: 0m, RefundPayable: 0m, CancellationRetention: 678_000m,
            OutstandingBalance: 0m, PendingPayments: 0m, PublishedInPeriod: false, Unpriced: false, NeedsReconciliation: false);

        var lines = new[] { remoteCombo, localMap, cancelledWithRetention };
        var report = new MonthlyFinancialReport(2026, 11, null, "BR-FIN-v3.2",
            period.StartUtc, period.EndUtc, period.EndUtc, Coverage, true, lines);
        var config = new SurveyPricingEstimateOptions();

        var summary = FinancialReportCalculator.CalculateOperatingCosts(
            report.Lines,
            report.NetRevenue,
            report.CancellationRetention,
            pricingConfigVersion: 3,
            pricingConfigSource: "DATABASE",
            config: config);

        // Published flights: 2 (COMBO) + 1 (MAP) = 3 flights; local orders: 1 (MAP <= 20 km)
        Assert.Equal(3, summary.PricingConfigVersion);
        Assert.Equal("DATABASE", summary.PricingConfigSource);
        Assert.Equal(3, summary.PublishedFlightCount);
        Assert.Equal(1, summary.LocalPublishedOrderCount);
        Assert.Equal(400_000m, summary.PublishedTravelFees);
        // Pure service net revenue = (5,500,000 + 2,550,000) - 400,000 = 7,650,000 -> 10% = 765,000
        Assert.Equal(7_650_000m, summary.PureServiceNetRevenue);
        Assert.Equal(765_000m, summary.EstimatedManagerCommission);
        // Travel & local fuel = 400,000 + 1 * 150,000 = 550,000
        Assert.Equal(550_000m, summary.EstimatedTravelAndLocalAllowance);
        // Reflight reserve = 3 * 30,000 = 90,000
        Assert.Equal(90_000m, summary.EstimatedReflightReserve);
        // Total operating costs = 1,940,000 + 765,000 + 550,000 + 90,000 = 3,345,000
        Assert.Equal(3_345_000m, summary.TotalOperatingCosts);
        // Estimated net profit = (8,050,000 + 678,000) - 3,345,000 = 5,383,000
        Assert.Equal(5_383_000m, summary.EstimatedNetProfit);
        Assert.Equal(61.7m, summary.EstimatedNetProfitMarginPercent);
    }

    [Fact]
    public void OperatingCostsCalculatorAppliesCustomAdminConfigValues()
    {
        var localMap = new FinancialReportLine(
            Guid.CreateVersion7(), "SO-MAP-1", "MAP",
            PublishedServiceValue: 2_260_000m, ServiceRefunds: 0m, CashReceipts: 2_260_000m, CashRefunds: 0m,
            DepositsHeld: 0m, RefundableExcess: 0m, RefundPayable: 0m, CancellationRetention: 0m,
            OutstandingBalance: 0m, PendingPayments: 0m, PublishedInPeriod: true, Unpriced: false, NeedsReconciliation: false)
        {
            TravelFee = 0m,
            DistanceKm = 12m
        };
        var customConfig = new SurveyPricingEstimateOptions
        {
            MonthlyFixedCost = 2_100_000m,
            ManagerCommissionRate = 0.12m,
            LocalCarFuelAllowance = 180_000m,
            ReflightReservePerFlight = 40_000m
        };

        var summary = FinancialReportCalculator.CalculateOperatingCosts(
            [localMap],
            netRevenue: 2_260_000m,
            cancellationRetention: 0m,
            pricingConfigVersion: 5,
            pricingConfigSource: "DATABASE",
            config: customConfig);

        // Manager = 2,260,000 * 0.12 = 271,200; Local fuel = 180,000; Reflight = 40,000; Fixed = 2,100,000 -> Total = 2,591,200
        Assert.Equal(271_200m, summary.EstimatedManagerCommission);
        Assert.Equal(180_000m, summary.EstimatedTravelAndLocalAllowance);
        Assert.Equal(40_000m, summary.EstimatedReflightReserve);
        Assert.Equal(2_591_200m, summary.TotalOperatingCosts);
        Assert.Equal(-331_200m, summary.EstimatedNetProfit);
    }

    [Fact]
    public void QuarterAndYearPeriodsResolveVietnamBoundariesAndScaleFixedCost()
    {
        Assert.True(FinancialReportPeriod.TryResolve(2026, month: null, quarter: 4, periodType: null, out var q4));
        Assert.NotNull(q4);
        Assert.Equal(FinancialReportPeriod.TypeQuarter, q4.PeriodType);
        Assert.Equal(4, q4.Quarter);
        Assert.Equal(3, q4.MonthCount);
        Assert.Equal(new DateTimeOffset(2026, 9, 30, 17, 0, 0, TimeSpan.Zero), q4.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 17, 0, 0, TimeSpan.Zero), q4.EndUtc);
        Assert.Equal(3, q4.GetMonthSubPeriods().Count);

        Assert.True(FinancialReportPeriod.TryResolve(2026, month: null, quarter: null, periodType: "YEAR", out var y2026));
        Assert.NotNull(y2026);
        Assert.Equal(FinancialReportPeriod.TypeYear, y2026.PeriodType);
        Assert.Equal(12, y2026.MonthCount);
        Assert.Equal(new DateTimeOffset(2025, 12, 31, 17, 0, 0, TimeSpan.Zero), y2026.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 17, 0, 0, TimeSpan.Zero), y2026.EndUtc);
        Assert.Equal(12, y2026.GetMonthSubPeriods().Count);

        // Reject conflicting month + quarter
        Assert.False(FinancialReportPeriod.TryResolve(2026, month: 10, quarter: 4, periodType: null, out _));

        // Year fixed cost = 12 * 1,940,000 = 23,280,000
        var yearlyCosts = FinancialReportCalculator.CalculateOperatingCosts(
            [],
            netRevenue: 0m,
            cancellationRetention: 0m,
            pricingConfigVersion: 1,
            pricingConfigSource: "DATABASE",
            config: new SurveyPricingEstimateOptions(),
            monthCount: 12);
        Assert.Equal(23_280_000m, yearlyCosts.MonthlyFixedCost);
        Assert.Equal(12, yearlyCosts.PeriodMonthCount);
        Assert.Equal(1_940_000m, yearlyCosts.FixedCostPerMonth);
    }

    [Fact]
    public void MonthlyBreakdownSumsMatchQuarterTotalsAcrossMultipleMonths()
    {
        var orderOct = Guid.CreateVersion7();
        var orderNov = Guid.CreateVersion7();
        var octRows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { order_number = "SO-OCT", scope = "V3", final_price = 2_550_000, status = "COMPLETED", created_at = "2026-10-05T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { amount = 2_550_000, published_at = "2026-10-10T03:00:00Z" }), false),
            new FinancialHistoryRow(4, "survey_funding_receipts", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { amount = 2_550_000, received_at = "2026-10-10T03:00:00Z" }), false)
        };
        var novRows = new[]
        {
            new FinancialHistoryRow(5, "survey_orders", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-NOV", scope = "V3", final_price = 5_500_000, status = "COMPLETED", created_at = "2026-11-05T03:00:00Z" }), false),
            new FinancialHistoryRow(6, "order_commercial_snapshots", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 400_000, distance_km = 60 }), false),
            new FinancialHistoryRow(7, "original_service_publication", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 5_500_000, published_at = "2026-11-12T03:00:00Z" }), false),
            new FinancialHistoryRow(8, "survey_funding_receipts", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 5_500_000, received_at = "2026-11-12T03:00:00Z" }), false)
        };

        var q4 = FinancialReportPeriod.CreateQuarter(2026, 4);
        var config = new SurveyPricingEstimateOptions();
        var grouped = new[] { octRows, novRows };

        var breakdown = FinancialReportCalculator.CalculateMonthlyBreakdown(
            grouped, q4, q4.EndUtc, Coverage, service: null, pricingConfigVersion: 1, pricingConfigSource: "DATABASE", config);

        Assert.Equal(3, breakdown.Count);
        Assert.Equal(10, breakdown[0].Month);
        Assert.Equal(2_550_000m, breakdown[0].NetRevenue);
        Assert.Equal(11, breakdown[1].Month);
        Assert.Equal(5_500_000m, breakdown[1].NetRevenue);
        Assert.Equal(12, breakdown[2].Month);
        Assert.Equal(0m, breakdown[2].NetRevenue);

        Assert.Equal(8_050_000m, breakdown.Sum(x => x.NetRevenue));
        Assert.Equal(8_050_000m, breakdown.Sum(x => x.NetCash));
        Assert.Equal(5_820_000m, breakdown.Sum(x => x.MonthlyFixedCost));
        Assert.Equal(765_000m, breakdown.Sum(x => x.EstimatedManagerCommission));
        Assert.Equal(550_000m, breakdown.Sum(x => x.EstimatedTravelAndLocalAllowance));
        Assert.Equal(90_000m, breakdown.Sum(x => x.EstimatedReflightReserve));
        Assert.Equal(7_225_000m, breakdown.Sum(x => x.TotalOperatingCosts));
        Assert.Equal(825_000m, breakdown.Sum(x => x.EstimatedNetProfit));
    }

    [Fact]
    public void CancellationRefundTracksPayableBeforeTransferAndReducesNetCashAfterTransfer()
    {
        var pendingRows = new List<FinancialHistoryRow>
        {
            Row(1, "survey_orders", new { order_number = "ORD-CAN", status = "CANCELLED", created_at = "2026-11-01T00:00:00Z" }),
            Row(2, "order_commercial_snapshots", new { service_code = "COMBO" }),
            Row(3, "survey_funding_receipts", new { amount = 1_000_000, deposit_obligation_id = OrderId, received_at = "2026-11-02T00:00:00Z" }),
            Row(4, "cancellation_retentions", new { amount = 600_000, recorded_at = "2026-11-03T00:00:00Z" }),
            Row(5, "survey_refund_obligations", new { amount = 400_000, status = "RESERVED", origin_kind = "CANCELLATION_RETURN" })
        };
        var pending = Calculate(pendingRows);
        Assert.Equal(400_000m, pending.RefundPayable);
        Assert.Equal(0m, pending.CashRefunds);
        Assert.Equal(1_000_000m, pending.CashReceipts - pending.CashRefunds);
        Assert.Equal(0m, pending.NetRevenue);

        pendingRows.Add(Row(6, "survey_refund_obligations", new { amount = 400_000, status = "COMPLETED", completed_at = "2026-11-04T00:00:00Z", origin_kind = "CANCELLATION_RETURN" }));
        var completed = Calculate(pendingRows);
        Assert.Equal(0m, completed.RefundPayable);
        Assert.Equal(400_000m, completed.CancellationRefunds);
        Assert.Equal(0m, completed.CompletedRefunds);
        Assert.Equal(400_000m, completed.CashRefunds);
        Assert.Equal(600_000m, completed.CashReceipts - completed.CashRefunds);
        Assert.Equal(0m, completed.NetRevenue);
        Assert.Equal(0m, completed.FundingReversals);
    }

    [Fact]
    public void YearOperatingCostsOnlyChargeFixedCostForStartedAndOperatingMonths()
    {
        var novCoverage = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        var dec15Now = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        var year2026 = FinancialReportPeriod.CreateYear(2026);
        var defaultConfig = new SurveyPricingEstimateOptions();

        var (costs, breakdown) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdown(
            groupedOrderRows: [],
            period: year2026,
            now: dec15Now,
            coverage: novCoverage,
            service: null,
            configHistory: [],
            fallbackOptions: defaultConfig);

        Assert.Equal(12, breakdown.Count);
        Assert.Equal(2, costs.PeriodMonthCount);
        Assert.Equal(3_880_000m, costs.MonthlyFixedCost);
        Assert.All(breakdown.Take(10), m => Assert.Equal(0m, m.MonthlyFixedCost));
        Assert.Equal(1_940_000m, breakdown[10].MonthlyFixedCost);
        Assert.Equal(1_940_000m, breakdown[11].MonthlyFixedCost);
    }

    [Fact]
    public void ServiceFilteredReportOmitsFixedCostAndReconcilesWithAllReport()
    {
        var orderOct = Guid.CreateVersion7();
        var orderNov = Guid.CreateVersion7();
        var octRows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { order_number = "SO-MAP", scope = "V3", final_price = 2_550_000, status = "COMPLETED", created_at = "2026-10-05T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { amount = 2_550_000, published_at = "2026-10-10T03:00:00Z" }), false)
        };
        var novRows = new[]
        {
            new FinancialHistoryRow(4, "survey_orders", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-COMBO", scope = "V3", final_price = 5_500_000, status = "COMPLETED", created_at = "2026-11-05T03:00:00Z" }), false),
            new FinancialHistoryRow(5, "order_commercial_snapshots", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 400_000, distance_km = 60 }), false),
            new FinancialHistoryRow(6, "original_service_publication", orderNov, orderNov, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 5_500_000, published_at = "2026-11-12T03:00:00Z" }), false)
        };
        var q4 = FinancialReportPeriod.CreateQuarter(2026, 4);
        var defaultConfig = new SurveyPricingEstimateOptions();
        var grouped = new[] { octRows, novRows };

        var (allCosts, _) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdown(
            grouped, q4, q4.EndUtc, Coverage, service: null, configHistory: [], fallbackOptions: defaultConfig);
        var (mapCosts, mapBreakdown) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdown(
            grouped, q4, q4.EndUtc, Coverage, service: "MAP", configHistory: [], fallbackOptions: defaultConfig);
        var (comboCosts, comboBreakdown) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdown(
            grouped, q4, q4.EndUtc, Coverage, service: "COMBO", configHistory: [], fallbackOptions: defaultConfig);

        Assert.Equal(0m, mapCosts.MonthlyFixedCost);
        Assert.Equal(0, mapCosts.PeriodMonthCount);
        Assert.All(mapBreakdown, m => Assert.Equal(0m, m.MonthlyFixedCost));
        Assert.Equal(2_115_000m, mapCosts.EstimatedNetProfit);

        Assert.Equal(0m, comboCosts.MonthlyFixedCost);
        Assert.Equal(0, comboCosts.PeriodMonthCount);
        Assert.All(comboBreakdown, m => Assert.Equal(0m, m.MonthlyFixedCost));
        Assert.Equal(4_530_000m, comboCosts.EstimatedNetProfit);

        Assert.Equal(825_000m, allCosts.EstimatedNetProfit);
        Assert.Equal(allCosts.EstimatedNetProfit, mapCosts.EstimatedNetProfit + comboCosts.EstimatedNetProfit - allCosts.MonthlyFixedCost);
    }

    [Fact]
    public void QuarterCommissionEqualsSumOfMonthsAndUsesHistoricalConfigPerMonth()
    {
        var orderOct = Guid.CreateVersion7();
        var rows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { order_number = "SO-OCT", scope = "V3", final_price = 5_000_000, status = "COMPLETED", created_at = "2026-10-05T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderOct, orderOct, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { amount = 5_000_000, published_at = "2026-10-10T03:00:00Z" }), false),
            new FinancialHistoryRow(4, "survey_refund_obligations", orderOct, orderOct, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 1_000_000, completed_at = "2026-11-10T03:00:00Z", origin_kind = "COMPLAINT_REFUND" }), false)
        };
        var q4 = FinancialReportPeriod.CreateQuarter(2026, 4);
        var v1 = new FinancialReportCalculator.PricingConfigHistoryEntry(
            1, "DATABASE", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new SurveyPricingEstimateOptions { MonthlyFixedCost = 1_940_000m, ManagerCommissionRate = 0.10m });
        var v2 = new FinancialReportCalculator.PricingConfigHistoryEntry(
            2, "DATABASE", new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
            new SurveyPricingEstimateOptions { MonthlyFixedCost = 2_100_000m, ManagerCommissionRate = 0.12m });

        var (costs, breakdown) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdown(
            [rows], q4, q4.EndUtc, Coverage, service: null, configHistory: [v1, v2], fallbackOptions: v1.Options);

        // Item 5: Oct commission = 500,000; Nov commission = 0 (not negative); Quarter total = 500,000 matching breakdown sum
        Assert.Equal(500_000m, breakdown[0].EstimatedManagerCommission);
        Assert.Equal(0m, breakdown[1].EstimatedManagerCommission);
        Assert.Equal(500_000m, costs.EstimatedManagerCommission);
        Assert.Equal(breakdown.Sum(x => x.EstimatedManagerCommission), costs.EstimatedManagerCommission);
        Assert.Equal(breakdown.Sum(x => x.TotalOperatingCosts), costs.TotalOperatingCosts);
        Assert.Equal(breakdown.Sum(x => x.EstimatedNetProfit), costs.EstimatedNetProfit);

        // Item 6: Oct/Nov use v1 (1,940,000); Dec uses v2 (2,100,000) -> Q4 = 5,980,000
        Assert.Equal(1_940_000m, breakdown[0].MonthlyFixedCost);
        Assert.Equal(1_940_000m, breakdown[1].MonthlyFixedCost);
        Assert.Equal(2_100_000m, breakdown[2].MonthlyFixedCost);
        Assert.Equal(5_980_000m, costs.MonthlyFixedCost);
        Assert.Equal(2, costs.PricingConfigVersion);
        Assert.True(costs.UsesMultipleConfigVersions);
    }

    [Fact]
    public void ReportFingerprintReflectsOperatingCostsAndMonthlyBreakdownChanges()
    {
        var period = FinancialReportPeriod.Create(2026, 11);
        var line = Calculate(BaseRows());
        var costA = FinancialReportCalculator.CalculateOperatingCosts(
            [line], 0m, 0m, 1, "DATABASE", new SurveyPricingEstimateOptions { MonthlyFixedCost = 1_940_000m });
        var costB = costA with { MonthlyFixedCost = 2_100_000m, TotalOperatingCosts = 2_100_000m, EstimatedNetProfit = -2_100_000m };

        var reportA = new MonthlyFinancialReport(2026, 11, null, "BR-FIN-v3.3",
            period.StartUtc, period.EndUtc, period.EndUtc, Coverage, true, [line])
        {
            OperatingCosts = costA
        };
        var reportB = reportA with { OperatingCosts = costB };

        Assert.NotEqual(reportA.ReportFingerprint, reportB.ReportFingerprint);
    }

    [Fact]
    public void PriorPeriodClosedOrdersAreNotRelevantWhileOpenBalancesAndPeriodActivityStayRelevant()
    {
        var dec = FinancialReportPeriod.Create(2026, 12);

        // Order A: completed & fully paid in Nov -> closed with 0 activity and 0 balance in Dec
        var orderAId = Guid.CreateVersion7();
        var orderARows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderAId, orderAId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-A", scope = "V3", final_price = 4_800_000, status = "COMPLETED", created_at = "2026-11-10T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderAId, orderAId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "COMBO" }), false),
            new FinancialHistoryRow(3, "survey_funding_receipts", orderAId, orderAId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 4_800_000, received_at = "2026-11-18T03:00:00Z" }), false),
            new FinancialHistoryRow(4, "original_service_publication", orderAId, orderAId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 4_800_000, published_at = "2026-11-18T04:00:00Z" }), false)
        };

        // Order B: deposit received in Nov, idle in Dec -> no Dec activity, still holds deposit
        var orderBId = Guid.CreateVersion7();
        var orderBRows = new[]
        {
            new FinancialHistoryRow(5, "survey_orders", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-B", scope = "V3", status = "AWAITING_PRICING", created_at = "2026-11-25T03:00:00Z" }), false),
            new FinancialHistoryRow(6, "order_commercial_snapshots", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "MAP" }), false),
            new FinancialHistoryRow(7, "survey_funding_receipts", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 1_000_000, deposit_obligation_id = orderBId, received_at = "2026-11-25T04:00:00Z" }), false)
        };

        // Order C: created & deposit in Nov, published & final balance paid in Dec -> Dec activity + PublishedAt in Dec
        var orderCId = Guid.CreateVersion7();
        var orderCRows = new[]
        {
            new FinancialHistoryRow(8, "survey_orders", orderCId, orderCId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-C", scope = "V3", final_price = 3_000_000, status = "COMPLETED", created_at = "2026-11-28T03:00:00Z" }), false),
            new FinancialHistoryRow(9, "order_commercial_snapshots", orderCId, orderCId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "COMBO" }), false),
            new FinancialHistoryRow(10, "survey_funding_receipts", Guid.CreateVersion7(), orderCId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 1_000_000, deposit_obligation_id = orderCId, received_at = "2026-11-28T04:00:00Z" }), false),
            new FinancialHistoryRow(11, "survey_funding_receipts", Guid.CreateVersion7(), orderCId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 2_000_000, received_at = "2026-12-05T03:00:00Z" }), false),
            new FinancialHistoryRow(12, "original_service_publication", orderCId, orderCId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 3_000_000, published_at = "2026-12-05T04:00:00Z" }), false)
        };

        var lineA = FinancialReportCalculator.Calculate(orderARows, dec, Coverage)!;
        var lineB = FinancialReportCalculator.Calculate(orderBRows, dec, Coverage)!;
        var lineC = FinancialReportCalculator.Calculate(orderCRows, dec, Coverage)!;

        Assert.False(lineA.HasPeriodActivity);
        Assert.False(lineA.HasOpenBalanceOrFlags);
        Assert.False(lineA.IsRelevantToPeriod);
        Assert.Equal(DateTimeOffset.Parse("2026-11-18T04:00:00Z", System.Globalization.CultureInfo.InvariantCulture), lineA.PublishedAt);

        Assert.False(lineB.HasPeriodActivity);
        Assert.True(lineB.HasOpenBalanceOrFlags);
        Assert.True(lineB.IsRelevantToPeriod);
        Assert.Equal(1_000_000m, lineB.DepositsHeld);
        Assert.Null(lineB.PublishedAt);

        Assert.True(lineC.HasPeriodActivity);
        Assert.False(lineC.HasOpenBalanceOrFlags);
        Assert.True(lineC.IsRelevantToPeriod);
        Assert.Equal(3_000_000m, lineC.NetRevenue);
        Assert.Equal(2_000_000m, lineC.CashReceipts);
        Assert.Equal(DateTimeOffset.Parse("2026-12-05T04:00:00Z", System.Globalization.CultureInfo.InvariantCulture), lineC.PublishedAt);
    }

    [Fact]
    public void PerOrderOperatingCostsReconcileWithPeriodTotalsForPriorPeriodRefund()
    {
        var dec = FinancialReportPeriod.Create(2026, 12);
        var orderAId = Guid.CreateVersion7();
        var orderARows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderAId, orderAId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-A", scope = "V3", final_price = 5_000_000, status = "COMPLETED", created_at = "2026-12-02T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderAId, orderAId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderAId, orderAId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 5_000_000, published_at = "2026-12-05T03:00:00Z" }), false)
        };
        var orderBId = Guid.CreateVersion7();
        var orderBRows = new[]
        {
            new FinancialHistoryRow(4, "survey_orders", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-B", scope = "V3", final_price = 4_000_000, status = "COMPLETED", created_at = "2026-11-05T03:00:00Z" }), false),
            new FinancialHistoryRow(5, "order_commercial_snapshots", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(6, "original_service_publication", orderBId, orderBId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 4_000_000, published_at = "2026-11-10T03:00:00Z" }), false),
            new FinancialHistoryRow(7, "survey_refund_obligations", orderBId, orderBId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 1_000_000, completed_at = "2026-12-10T03:00:00Z", origin_kind = "COMPLAINT_REFUND" }), false)
        };

        var config = new SurveyPricingEstimateOptions
        {
            MonthlyFixedCost = 1_940_000m,
            ManagerCommissionRate = 0.10m,
            FreeRadiusKm = 20m,
            LocalCarFuelAllowance = 150_000m,
            ReflightReservePerFlight = 30_000m
        };
        var (costs, lines) = CalculateEnrichedReport([orderARows, orderBRows], dec, dec.EndUtc, service: null,
            [new FinancialReportCalculator.PricingConfigHistoryEntry(1, "DATABASE", Coverage, config)], config);

        var lineA = Assert.Single(lines, x => x.OrderId == orderAId);
        var lineB = Assert.Single(lines, x => x.OrderId == orderBId);
        Assert.Equal(500_000m, lineA.EstimatedManagerCommission);
        Assert.Equal(-100_000m, lineB.EstimatedManagerCommission);
        Assert.Equal(400_000m, costs.EstimatedManagerCommission);
        Assert.Equal(0m, costs.UnallocatedCommissionAdjustment);
        AssertPerOrderCostIdentities(costs, lines);
    }

    [Fact]
    public void PerOrderOperatingCostsReconcileAcrossTwoConfigVersionsInQuarter()
    {
        var q4 = FinancialReportPeriod.CreateQuarter(2026, 4);
        var orderOctId = Guid.CreateVersion7();
        var orderOctRows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderOctId, orderOctId, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { order_number = "SO-OCT", scope = "V3", final_price = 5_000_000, status = "COMPLETED", created_at = "2026-10-05T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderOctId, orderOctId, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 0, distance_km = 12 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderOctId, orderOctId, Coverage.AddMonths(9), JsonSerializer.SerializeToElement(new { amount = 5_000_000, published_at = "2026-10-10T03:00:00Z" }), false)
        };
        var orderDecId = Guid.CreateVersion7();
        var orderDecRows = new[]
        {
            new FinancialHistoryRow(4, "survey_orders", orderDecId, orderDecId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-DEC", scope = "V3", final_price = 3_000_000, status = "COMPLETED", created_at = "2026-12-06T03:00:00Z" }), false),
            new FinancialHistoryRow(5, "order_commercial_snapshots", orderDecId, orderDecId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 15 }), false),
            new FinancialHistoryRow(6, "original_service_publication", orderDecId, orderDecId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 3_000_000, published_at = "2026-12-10T03:00:00Z" }), false)
        };

        var v1 = new FinancialReportCalculator.PricingConfigHistoryEntry(1, "DATABASE", Coverage,
            new SurveyPricingEstimateOptions { MonthlyFixedCost = 1_940_000m, ManagerCommissionRate = 0.10m, LocalCarFuelAllowance = 150_000m, ReflightReservePerFlight = 30_000m });
        var v2 = new FinancialReportCalculator.PricingConfigHistoryEntry(2, "DATABASE", new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
            new SurveyPricingEstimateOptions { MonthlyFixedCost = 2_100_000m, ManagerCommissionRate = 0.12m, LocalCarFuelAllowance = 180_000m, ReflightReservePerFlight = 35_000m });

        var (costs, lines) = CalculateEnrichedReport([orderOctRows, orderDecRows], q4, q4.EndUtc, service: null, [v1, v2], v1.Options);

        var lineOct = Assert.Single(lines, x => x.OrderId == orderOctId);
        var lineDec = Assert.Single(lines, x => x.OrderId == orderDecId);
        Assert.Equal(500_000m, lineOct.EstimatedManagerCommission);
        Assert.Equal(150_000m, lineOct.EstimatedTravelAndLocalAllowance);
        Assert.Equal(60_000m, lineOct.EstimatedReflightReserve);
        Assert.Equal(360_000m, lineDec.EstimatedManagerCommission);
        Assert.Equal(180_000m, lineDec.EstimatedTravelAndLocalAllowance);
        Assert.Equal(35_000m, lineDec.EstimatedReflightReserve);
        Assert.True(costs.UsesMultipleConfigVersions);
        AssertPerOrderCostIdentities(costs, lines);
    }

    [Theory]
    [InlineData("MAP")]
    [InlineData("COMBO")]
    public void PerOrderOperatingCostsReconcileWhenFilteredByService(string serviceFilter)
    {
        var dec = FinancialReportPeriod.Create(2026, 12);
        var mapId = Guid.CreateVersion7();
        var mapRows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", mapId, mapId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-MAP", scope = "V3", final_price = 2_550_000, status = "COMPLETED", created_at = "2026-12-03T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", mapId, mapId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 10 }), false),
            new FinancialHistoryRow(3, "original_service_publication", mapId, mapId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 2_550_000, published_at = "2026-12-04T03:00:00Z" }), false)
        };
        var comboId = Guid.CreateVersion7();
        var comboRows = new[]
        {
            new FinancialHistoryRow(4, "survey_orders", comboId, comboId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-COMBO", scope = "V3", final_price = 5_500_000, status = "COMPLETED", created_at = "2026-12-05T03:00:00Z" }), false),
            new FinancialHistoryRow(5, "order_commercial_snapshots", comboId, comboId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 400_000, distance_km = 60 }), false),
            new FinancialHistoryRow(6, "original_service_publication", comboId, comboId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 5_500_000, published_at = "2026-12-06T03:00:00Z" }), false)
        };
        var config = new SurveyPricingEstimateOptions
        {
            MonthlyFixedCost = 1_940_000m,
            ManagerCommissionRate = 0.10m,
            FreeRadiusKm = 20m,
            LocalCarFuelAllowance = 150_000m,
            ReflightReservePerFlight = 30_000m
        };

        var (costs, lines) = CalculateEnrichedReport([mapRows, comboRows], dec, dec.EndUtc, service: serviceFilter,
            [new FinancialReportCalculator.PricingConfigHistoryEntry(1, "DATABASE", Coverage, config)], config);

        Assert.Equal(0m, costs.MonthlyFixedCost);
        Assert.Single(lines);
        AssertPerOrderCostIdentities(costs, lines);
    }

    [Fact]
    public void NegativeNetRevenueMonthUsesUnallocatedCommissionAdjustmentToReconcile()
    {
        var dec = FinancialReportPeriod.Create(2026, 12);
        var orderId = Guid.CreateVersion7();
        var rows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", orderId, orderId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { order_number = "SO-NEG", scope = "V3", final_price = 3_000_000, status = "COMPLETED", created_at = "2026-11-05T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", orderId, orderId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 10 }), false),
            new FinancialHistoryRow(3, "original_service_publication", orderId, orderId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(new { amount = 3_000_000, published_at = "2026-11-10T03:00:00Z" }), false),
            new FinancialHistoryRow(4, "survey_refund_obligations", orderId, orderId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 1_000_000, completed_at = "2026-12-10T03:00:00Z", origin_kind = "COMPLAINT_REFUND" }), false)
        };
        var config = new SurveyPricingEstimateOptions { MonthlyFixedCost = 1_940_000m, ManagerCommissionRate = 0.10m };

        var (costs, lines) = CalculateEnrichedReport([rows], dec, dec.EndUtc, service: null,
            [new FinancialReportCalculator.PricingConfigHistoryEntry(1, "DATABASE", Coverage, config)], config);

        var line = Assert.Single(lines);
        Assert.Equal(-100_000m, line.EstimatedManagerCommission);
        Assert.Equal(0m, costs.EstimatedManagerCommission);
        Assert.Equal(100_000m, costs.UnallocatedCommissionAdjustment);
        AssertPerOrderCostIdentities(costs, lines);
    }

    [Fact]
    public void PerOrderOperatingCostsDistinguishOrdersInsideAndOutsideFreeRadiusKm()
    {
        var dec = FinancialReportPeriod.Create(2026, 12);
        var localId = Guid.CreateVersion7();
        var localRows = new[]
        {
            new FinancialHistoryRow(1, "survey_orders", localId, localId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-LOCAL", scope = "V3", final_price = 2_550_000, status = "COMPLETED", created_at = "2026-12-02T03:00:00Z" }), false),
            new FinancialHistoryRow(2, "order_commercial_snapshots", localId, localId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "MAP", travel_fee = 0, distance_km = 18 }), false),
            new FinancialHistoryRow(3, "original_service_publication", localId, localId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 2_550_000, published_at = "2026-12-03T03:00:00Z" }), false)
        };
        var remoteId = Guid.CreateVersion7();
        var remoteRows = new[]
        {
            new FinancialHistoryRow(4, "survey_orders", remoteId, remoteId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { order_number = "SO-REMOTE", scope = "V3", final_price = 5_500_000, status = "COMPLETED", created_at = "2026-12-04T03:00:00Z" }), false),
            new FinancialHistoryRow(5, "order_commercial_snapshots", remoteId, remoteId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { service_code = "COMBO", travel_fee = 400_000, distance_km = 60 }), false),
            new FinancialHistoryRow(6, "original_service_publication", remoteId, remoteId, Coverage.AddMonths(11), JsonSerializer.SerializeToElement(new { amount = 5_500_000, published_at = "2026-12-05T03:00:00Z" }), false)
        };
        var config = new SurveyPricingEstimateOptions
        {
            MonthlyFixedCost = 1_940_000m,
            ManagerCommissionRate = 0.10m,
            FreeRadiusKm = 20m,
            LocalCarFuelAllowance = 150_000m,
            ReflightReservePerFlight = 30_000m
        };

        var (costs, lines) = CalculateEnrichedReport([localRows, remoteRows], dec, dec.EndUtc, service: null,
            [new FinancialReportCalculator.PricingConfigHistoryEntry(1, "DATABASE", Coverage, config)], config);

        var localLine = Assert.Single(lines, x => x.OrderId == localId);
        var remoteLine = Assert.Single(lines, x => x.OrderId == remoteId);
        Assert.True(localLine.IsLocalOrder);
        Assert.Equal(1, localLine.FlightCount);
        Assert.Equal(150_000m, localLine.EstimatedTravelAndLocalAllowance);
        Assert.Equal(30_000m, localLine.EstimatedReflightReserve);
        Assert.Equal(255_000m, localLine.EstimatedManagerCommission);

        Assert.False(remoteLine.IsLocalOrder);
        Assert.Equal(2, remoteLine.FlightCount);
        Assert.Equal(400_000m, remoteLine.EstimatedTravelAndLocalAllowance);
        Assert.Equal(60_000m, remoteLine.EstimatedReflightReserve);
        Assert.Equal(510_000m, remoteLine.EstimatedManagerCommission);
        AssertPerOrderCostIdentities(costs, lines);
    }

    private static (MonthlyOperatingCostSummary Costs, IReadOnlyList<FinancialReportLine> Lines) CalculateEnrichedReport(
        IReadOnlyList<FinancialHistoryRow[]> groupedRows,
        FinancialReportPeriod period,
        DateTimeOffset now,
        string? service,
        IReadOnlyList<FinancialReportCalculator.PricingConfigHistoryEntry> configs,
        SurveyPricingEstimateOptions fallback)
    {
        var cutoff = period.EndUtc < now ? period.EndUtc : now;
        var activityPeriod = period with { EndUtc = cutoff };
        var baseLines = groupedRows
            .Select(group => FinancialReportCalculator.Calculate(group, activityPeriod, Coverage))
            .Where(x => x is not null).Select(x => x!)
            .Where(x => (service is null || x.Service == service) && x.IsRelevantToPeriod)
            .ToArray();
        var (costs, _, enrichedLines) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdownWithOrders(
            groupedRows, period, now, Coverage, service, configs, fallback, baseLines);
        return (costs, enrichedLines);
    }

    private static void AssertPerOrderCostIdentities(
        MonthlyOperatingCostSummary costs,
        IReadOnlyList<FinancialReportLine> lines)
    {
        Assert.Equal(
            costs.EstimatedManagerCommission,
            lines.Sum(x => x.EstimatedManagerCommission) + costs.UnallocatedCommissionAdjustment);
        Assert.Equal(
            costs.EstimatedTravelAndLocalAllowance,
            lines.Sum(x => x.EstimatedTravelAndLocalAllowance));
        Assert.Equal(
            costs.EstimatedReflightReserve,
            lines.Sum(x => x.EstimatedReflightReserve));
        Assert.Equal(
            costs.EstimatedNetProfit,
            lines.Sum(x => x.EstimatedContribution) - costs.MonthlyFixedCost - costs.UnallocatedCommissionAdjustment);
    }

    private static FinancialReportLine Calculate(List<FinancialHistoryRow> rows) =>
        FinancialReportCalculator.Calculate(rows.ToArray(), FinancialReportPeriod.Create(2026, 11), Coverage)!;
    private static List<FinancialHistoryRow> BaseRows() =>
    [
        Row(1, "survey_orders", new { order_number = "ORD-1", final_price = 60000, status = "AWAITING_SETTLEMENT", created_at = "2026-10-01T00:00:00Z" }),
        Row(2, "order_commercial_snapshots", new { service_code = "MAP" })
    ];
    private static FinancialHistoryRow Row(long sequence, string source, object data) =>
        new(sequence, source, OrderId, OrderId, Coverage.AddMonths(10), JsonSerializer.SerializeToElement(data), false);
}
