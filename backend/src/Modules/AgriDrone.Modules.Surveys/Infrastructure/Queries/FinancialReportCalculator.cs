using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Reports;

namespace AgriDrone.Modules.Surveys.Infrastructure.Queries;

internal static class FinancialReportCalculator
{
    public static FinancialReportLine? Calculate(FinancialHistoryRow[] history, FinancialReportPeriod period, DateTimeOffset coverage)
    {
        var latest = history.GroupBy(x => (x.Source, x.SourceId)).Select(x => x.MaxBy(y => y.Sequence)!)
            .Where(x => !x.Deleted).ToArray();
        var order = latest.SingleOrDefault(x => x.Source == "survey_orders");
        if (order is null) return null;
        var snapshot = latest.SingleOrDefault(x => x.Source == "order_commercial_snapshots");
        var service = snapshot?.Text("service_code") ?? order.Text("booked_service_code") ?? "UNKNOWN";
        if (service is not ("MAP" or "COMBO")) service = "UNKNOWN";
        // The migration records the first actual publication atomically with the source transaction.
        var recordedSale = history.Where(x => x.Source == "original_service_publication").MinBy(x => x.Sequence);
        var sale = recordedSale ?? history.Where(x => x.Source == "legacy_service_publication")
            .MinBy(x => x.Time("published_at"));
        var saleAt = sale?.Time("published_at");
        var invoice = sale?.Money("amount") ?? 0;
        var total = order.Money("final_price");
        var unpriced = order.Text("final_price") is null;
        var cancelled = string.Equals(order.Text("status"), "CANCELLED", StringComparison.OrdinalIgnoreCase);
        var released = recordedSale is not null || string.Equals(order.Text("status"), "COMPLETED", StringComparison.OrdinalIgnoreCase);
        var reconciles = (released && sale is null) || (sale is null && history.Any(x => x.Source == "survey_results" && x.Time("published_at") is not null)) || service == "UNKNOWN" || order.Time("created_at") < coverage ||
            (sale is not null && (invoice <= 0 || saleAt is null));
        var receipts = latest.Where(x => x.Source == "survey_funding_receipts").ToArray();
        var payments = latest.Where(x => x.Source == "survey_payments" && x.Time("confirmed_at") is not null &&
            x.Text("purpose") != "OrderDeposit" &&
            !(x.Text("purpose") == "FinalBalance" && receipts.Any(r => r.Text("deposit_obligation_id") is null)) &&
            !receipts.Any(r =>
                !string.IsNullOrEmpty(r.Text("provider")) &&
                !string.IsNullOrEmpty(r.Text("provider_transaction_id")) &&
                r.Text("provider") == x.Text("provider") &&
                r.Text("provider_transaction_id") == x.Text("provider_reference"))).ToArray();
        var pendingPayments = latest.Where(x => x.Source == "survey_payments" &&
            x.Text("status") is "PENDING" or "PROCESSING").Sum(x => x.Money("amount"));
        var received = receipts.Sum(x => x.Money("amount")) + payments.Sum(x => x.Money("amount"));
        var cashIn = receipts.Where(x => period.Contains(x.Time("received_at"))).Sum(x => x.Money("amount")) +
            payments.Where(x => period.Contains(x.Time("confirmed_at"))).Sum(x => x.Money("amount"));
        var complaintRefunds = latest
            .Where(x => x.Source == "survey_refund_obligations" && IsComplaintRefund(x))
            .ToArray();
        var completed = complaintRefunds.Where(x => x.Time("completed_at") is not null).ToArray();
        var quality = latest.Where(x => x.Source == "quality_refund_cases" && x.Time("transferred_at") is not null &&
            !completed.Any(r => r.Text("origin_decision_id") == x.SourceId.ToString())).ToArray();
        var reversals = latest.Where(x => x.Source == "survey_funding_reversals").ToArray();
        reconciles |= receipts.Any(r => string.Equals(r.Text("requires_reconciliation"), "true", StringComparison.OrdinalIgnoreCase)) ||
            reversals.Any(r => r.Text("cash_amount") is not null && r.Text("funding_receipt_id") is null);
        var completedInPeriod = completed.Where(x => period.Contains(x.Time("completed_at"))).ToArray();
        var overpayment = 0m;
        var cancellation = 0m;
        var serviceFailure = 0m;
        var complaint = completedInPeriod.Sum(x => x.Money("amount"));
        var legacyComplaint = quality.Where(x => period.Contains(x.Time("transferred_at"))).Sum(x => x.Money("approved_amount"));
        var completedBankRefunds = complaint;
        var unclassified = 0m;
        var reversedDepositCash = reversals.Sum(ReconciledReversalCash);
        var refunded = completed.Sum(x => x.Money("amount")) + quality.Sum(x => x.Money("approved_amount")) + reversedDepositCash;
        var cashOut = completedBankRefunds + legacyComplaint +
            reversals.Where(x => period.Contains(x.Time("occurred_at"))).Sum(ReconciledReversalCash);
        var serviceRefunds = complaint + legacyComplaint;
        // A service-value refund requires a known original publication, otherwise reconcile it separately.
        if (sale is null && serviceRefunds > 0) { reconciles = true; serviceRefunds = 0; }
        var retentions = latest.Where(x => x.Source == "cancellation_retentions").ToArray();
        var retained = retentions.Sum(x => x.Money("amount"));
        var netFunding = Math.Max(0, received - refunded - retained);
        var excess = 0m;
        var receivedDeposits = receipts.Where(x => x.Text("deposit_obligation_id") is not null).Sum(x => x.Money("amount")) +
            payments.Where(x => x.Text("purpose") == "BaselineDeposit").Sum(x => x.Money("amount"));
        var remainingDeposits = Math.Max(0, receivedDeposits - reversedDepositCash - retained);
        var held = !released && !cancelled ? Math.Min(remainingDeposits, netFunding) : 0;
        var payable = complaintRefunds.Where(x => x.Time("completed_at") is null &&
            !string.Equals(x.Text("status"), "CANCELLED", StringComparison.OrdinalIgnoreCase)).Sum(x => x.Money("amount")) +
            latest.Where(x => x.Source == "quality_refund_cases" &&
                string.Equals(x.Text("status"), "Approved", StringComparison.OrdinalIgnoreCase) &&
                !complaintRefunds.Any(r => r.Text("origin_decision_id") == x.SourceId.ToString()))
                .Sum(x => x.Money("approved_amount"));
        // Complaint refunds do not manufacture new arrears against an already released invoice.
        var outstanding = !cancelled && !released && !unpriced ? Math.Max(0, total - netFunding) : 0;
        var isLegacy = string.Equals(order.Text("scope"), "LEGACY", StringComparison.OrdinalIgnoreCase);
        var serviceName = order.Text("service_name") ?? service switch
        {
            "MAP" => "Chỉ bay bản đồ",
            "COMBO" => "Combo bản đồ + khảo sát sức khỏe cây",
            _ => string.Empty
        };
        var requestKind = order.Text("request_kind") switch
        {
            "NEW_CUSTOMER" or "EXISTING_TENANT_NEW_FARM" or "FIRST" => "FIRST",
            "EXISTING_FARM_SURVEY" or "FOLLOW_UP" => "FOLLOW_UP",
            _ => null
        };
        decimal? pricePerPole = null;
        decimal? mappingPricePerPole = null;
        decimal? plantHealthPricePerPole = null;
        int? mappingPoleCount = null;
        int? plantHealthPoleCount = null;
        decimal? mappingSubtotal = null;
        decimal? plantHealthSubtotal = null;
        if (!isLegacy)
        {
            pricePerPole = snapshot?.NullableMoney("price_per_pole");
            mappingPoleCount = order.NullableInt("invoice_verified_billable_pole_count")
                ?? order.NullableInt("verified_billable_pole_count");
            if (service == "COMBO")
            {
                mappingPricePerPole = snapshot?.NullableMoney("mapping_price_per_pole");
                plantHealthPricePerPole = snapshot?.NullableMoney("plant_health_price_per_pole");
                plantHealthPoleCount = order.NullableInt("invoice_plant_health_pole_count");
                if (mappingPoleCount.HasValue && mappingPricePerPole.HasValue)
                    mappingSubtotal = mappingPoleCount.Value * mappingPricePerPole.Value;
                if (plantHealthPoleCount.HasValue && plantHealthPricePerPole.HasValue)
                    plantHealthSubtotal = plantHealthPoleCount.Value * plantHealthPricePerPole.Value;
            }
        }
        var travelFee = order.NullableMoney("invoice_travel_fee") ?? snapshot?.NullableMoney("travel_fee") ?? 0m;
        var distanceKm = snapshot?.NullableMoney("distance_km");
        return new(order.OrderId, order.Text("order_number") ?? order.OrderId.ToString(), service,
            period.Contains(saleAt) ? invoice : 0, serviceRefunds, cashIn, cashOut, held, excess, payable,
            retentions.Where(x => period.Contains(x.Time("recorded_at"))).Sum(x => x.Money("amount")),
            outstanding, pendingPayments, period.Contains(saleAt), !cancelled && !released && unpriced, reconciles)
        {
            OwnerName = order.Text("owner_name") ?? string.Empty,
            RequestKind = requestKind,
            FarmName = order.Text("farm_name") ?? string.Empty,
            FarmCode = order.Text("farm_code"),
            OrderCreatedAt = order.Time("created_at")?.ToUniversalTime(),
            IsLegacy = isLegacy,
            ServiceName = serviceName,
            PricePerPole = pricePerPole,
            MappingPricePerPole = mappingPricePerPole,
            PlantHealthPricePerPole = plantHealthPricePerPole,
            MappingPoleCount = mappingPoleCount,
            PlantHealthPoleCount = plantHealthPoleCount,
            MappingSubtotal = mappingSubtotal,
            PlantHealthSubtotal = plantHealthSubtotal,
            TravelFee = travelFee,
            DistanceKm = distanceKm,
            OverpaymentRefunds = overpayment,
            CancellationRefunds = cancellation,
            ServiceFailureRefunds = serviceFailure,
            ComplaintRefunds = complaint + legacyComplaint,
            UnclassifiedRefunds = unclassified
        };
    }

    public static MonthlyOperatingCostSummary CalculateOperatingCosts(
        IReadOnlyList<FinancialReportLine> lines,
        decimal netRevenue,
        decimal cancellationRetention,
        int pricingConfigVersion,
        string pricingConfigSource,
        SurveyPricingEstimateOptions config,
        int monthCount = 1)
    {
        var normalizedMonthCount = Math.Max(1, monthCount);
        var publishedLines = lines.Where(x => x.PublishedInPeriod).ToArray();
        var publishedFlightCount = publishedLines.Sum(x =>
            string.Equals(x.Service, "COMBO", StringComparison.OrdinalIgnoreCase) ? 2 : 1);
        var publishedTravelFees = publishedLines.Sum(x => Math.Max(0m, x.TravelFee));
        var localPublishedOrderCount = publishedLines.Count(x =>
            x.TravelFee <= 0m && (!x.DistanceKm.HasValue || x.DistanceKm.Value <= config.FreeRadiusKm));

        var pureServiceNetRevenue = Math.Max(0m, netRevenue - publishedTravelFees);
        var estimatedManagerCommission = Math.Round(
            pureServiceNetRevenue * config.ManagerCommissionRate,
            0,
            MidpointRounding.AwayFromZero);
        var estimatedTravelAndLocalAllowance = publishedTravelFees +
            (localPublishedOrderCount * config.LocalCarFuelAllowance);
        var estimatedReflightReserve = publishedFlightCount * config.ReflightReservePerFlight;
        var fixedCostPerMonth = config.MonthlyFixedCost;
        var periodFixedCost = fixedCostPerMonth * normalizedMonthCount;

        var totalOperatingCosts = periodFixedCost +
            estimatedManagerCommission +
            estimatedTravelAndLocalAllowance +
            estimatedReflightReserve;
        var totalIncome = netRevenue + cancellationRetention;
        var estimatedNetProfit = totalIncome - totalOperatingCosts;
        decimal? marginPercent = totalIncome > 0m
            ? Math.Round((estimatedNetProfit / totalIncome) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        return new MonthlyOperatingCostSummary(
            PricingConfigVersion: pricingConfigVersion,
            PricingConfigSource: pricingConfigSource,
            MonthlyFixedCost: periodFixedCost,
            ManagerCommissionRate: config.ManagerCommissionRate,
            LocalCarFuelAllowance: config.LocalCarFuelAllowance,
            ReflightReservePerFlight: config.ReflightReservePerFlight,
            PublishedFlightCount: publishedFlightCount,
            LocalPublishedOrderCount: localPublishedOrderCount,
            PublishedTravelFees: publishedTravelFees,
            PureServiceNetRevenue: pureServiceNetRevenue,
            EstimatedManagerCommission: estimatedManagerCommission,
            EstimatedTravelAndLocalAllowance: estimatedTravelAndLocalAllowance,
            EstimatedReflightReserve: estimatedReflightReserve,
            TotalOperatingCosts: totalOperatingCosts,
            EstimatedNetProfit: estimatedNetProfit,
            EstimatedNetProfitMarginPercent: marginPercent,
            PeriodMonthCount: normalizedMonthCount,
            FixedCostPerMonth: fixedCostPerMonth);
    }

    public static IReadOnlyList<FinancialReportMonthlyBreakdownItem> CalculateMonthlyBreakdown(
        IReadOnlyList<FinancialHistoryRow[]> groupedOrderRows,
        FinancialReportPeriod period,
        DateTimeOffset now,
        DateTimeOffset coverage,
        string? service,
        int pricingConfigVersion,
        string pricingConfigSource,
        SurveyPricingEstimateOptions config)
    {
        var subPeriods = period.GetMonthSubPeriods();
        var items = new List<FinancialReportMonthlyBreakdownItem>(subPeriods.Count);

        foreach (var monthPeriod in subPeriods)
        {
            var monthCutoff = monthPeriod.EndUtc < now ? monthPeriod.EndUtc : now;
            var monthActivity = monthPeriod with { EndUtc = monthCutoff };
            var monthLines = groupedOrderRows
                .Select(orderRows => Calculate(orderRows, monthActivity, coverage))
                .Where(x => x is not null)
                .Select(x => x!)
                .Where(x => service is null || x.Service == service)
                .ToArray();

            var publishedServiceValue = monthLines.Sum(x => x.PublishedServiceValue);
            var completedRefunds = monthLines.Sum(x => x.CompletedRefunds);
            var netRevenue = publishedServiceValue - completedRefunds;
            var cashReceipts = monthLines.Sum(x => x.CashReceipts);
            var cashRefunds = monthLines.Sum(x => x.CashRefunds);
            var netCash = cashReceipts - cashRefunds;
            var cancellationRetention = monthLines.Sum(x => x.CancellationRetention);
            var publishedOrders = monthLines.Count(x => x.PublishedInPeriod);

            var costs = CalculateOperatingCosts(
                monthLines,
                netRevenue,
                cancellationRetention,
                pricingConfigVersion,
                pricingConfigSource,
                config,
                monthCount: 1);

            items.Add(new FinancialReportMonthlyBreakdownItem(
                Year: monthPeriod.Year,
                Month: monthPeriod.Month ?? 1,
                PublishedOrders: publishedOrders,
                PublishedServiceValue: publishedServiceValue,
                CompletedRefunds: completedRefunds,
                NetRevenue: netRevenue,
                CashReceipts: cashReceipts,
                CashRefunds: cashRefunds,
                NetCash: netCash,
                CancellationRetention: cancellationRetention,
                MonthlyFixedCost: costs.MonthlyFixedCost,
                EstimatedManagerCommission: costs.EstimatedManagerCommission,
                EstimatedTravelAndLocalAllowance: costs.EstimatedTravelAndLocalAllowance,
                EstimatedReflightReserve: costs.EstimatedReflightReserve,
                TotalOperatingCosts: costs.TotalOperatingCosts,
                EstimatedNetProfit: costs.EstimatedNetProfit,
                EstimatedNetProfitMarginPercent: costs.EstimatedNetProfitMarginPercent));
        }

        return items;
    }

    private static decimal ReconciledReversalCash(FinancialHistoryRow reversal) =>
        reversal.Text("cash_amount") is null
            ? reversal.Money("amount")
            : reversal.Text("funding_receipt_id") is not null ? reversal.Money("cash_amount") : 0;

    private static bool IsComplaintRefund(FinancialHistoryRow row) =>
        row.Text("origin_kind") is "COMPLAINT_REFUND" or "ComplaintRefund";
}
