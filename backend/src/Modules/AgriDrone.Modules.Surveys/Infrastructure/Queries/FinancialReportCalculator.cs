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
        var allRefundObligations = latest
            .Where(x => x.Source == "survey_refund_obligations")
            .ToArray();
        var completedObligations = allRefundObligations
            .Where(x => x.Time("completed_at") is not null)
            .ToArray();
        var completedComplaintObligations = completedObligations
            .Where(IsComplaintRefund)
            .ToArray();
        var quality = latest.Where(x => x.Source == "quality_refund_cases" && x.Time("transferred_at") is not null &&
            !completedComplaintObligations.Any(r => r.Text("origin_decision_id") == x.SourceId.ToString())).ToArray();
        var reversals = latest.Where(x => x.Source == "survey_funding_reversals").ToArray();
        reconciles |= receipts.Any(r => string.Equals(r.Text("requires_reconciliation"), "true", StringComparison.OrdinalIgnoreCase)) ||
            reversals.Any(r => r.Text("cash_amount") is not null && r.Text("funding_receipt_id") is null);
        var completedInPeriod = completedObligations.Where(x => period.Contains(x.Time("completed_at"))).ToArray();
        var overpayment = completedInPeriod.Where(IsOverpaymentRefund).Sum(x => x.Money("amount"));
        var cancellation = completedInPeriod.Where(IsCancellationRefund).Sum(x => x.Money("amount"));
        var serviceFailure = completedInPeriod.Where(IsServiceFailureRefund).Sum(x => x.Money("amount"));
        var complaint = completedInPeriod.Where(IsComplaintRefund).Sum(x => x.Money("amount"));
        var unclassified = completedInPeriod
            .Where(x => !IsOverpaymentRefund(x) && !IsCancellationRefund(x) && !IsServiceFailureRefund(x) && !IsComplaintRefund(x))
            .Sum(x => x.Money("amount"));
        var legacyComplaint = quality.Where(x => period.Contains(x.Time("transferred_at"))).Sum(x => x.Money("approved_amount"));
        var completedBankRefunds = complaint + cancellation + serviceFailure + overpayment + unclassified;
        var reversedDepositCash = reversals.Sum(ReconciledReversalCash);
        var refunded = completedObligations.Sum(x => x.Money("amount")) + quality.Sum(x => x.Money("approved_amount")) + reversedDepositCash;
        var cashOut = completedBankRefunds + legacyComplaint +
            reversals.Where(x => period.Contains(x.Time("occurred_at"))).Sum(ReconciledReversalCash);
        var serviceRefunds = complaint + legacyComplaint + unclassified;
        // A service-value refund requires a known original publication, otherwise reconcile it separately.
        if (sale is null && serviceRefunds > 0) { reconciles = true; serviceRefunds = 0; }
        var retentions = latest.Where(x => x.Source == "cancellation_retentions").ToArray();
        var retained = retentions.Sum(x => x.Money("amount"));
        var netFunding = Math.Max(0, received - refunded - retained);
        var openObligations = allRefundObligations
            .Where(x => x.Time("completed_at") is null &&
                        !string.Equals(x.Text("status"), "CANCELLED", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var excess = openObligations.Where(IsOverpaymentRefund).Sum(x => x.Money("amount"));
        var receivedDeposits = receipts.Where(x => x.Text("deposit_obligation_id") is not null).Sum(x => x.Money("amount")) +
            payments.Where(x => x.Text("purpose") == "BaselineDeposit").Sum(x => x.Money("amount"));
        var remainingDeposits = Math.Max(0, receivedDeposits - reversedDepositCash - retained);
        var held = !released && !cancelled ? Math.Max(0, Math.Min(remainingDeposits, netFunding) - excess) : 0;
        var payable = openObligations.Where(x => !IsOverpaymentRefund(x)).Sum(x => x.Money("amount")) +
            latest.Where(x => x.Source == "quality_refund_cases" &&
                string.Equals(x.Text("status"), "Approved", StringComparison.OrdinalIgnoreCase) &&
                !allRefundObligations.Any(r => IsComplaintRefund(r) && r.Text("origin_decision_id") == x.SourceId.ToString()))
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
            PublishedAt = saleAt?.ToUniversalTime(),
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
        var normalizedMonthCount = Math.Max(0, monthCount);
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
            FixedCostPerMonth: fixedCostPerMonth,
            UsesMultipleConfigVersions: false);
    }

    internal sealed record PricingConfigHistoryEntry(
        int VersionNumber,
        string Source,
        DateTimeOffset EffectiveFrom,
        SurveyPricingEstimateOptions Options);

    public static DateTimeOffset ResolveOperatingSinceUtc(
        IReadOnlyList<FinancialHistoryRow[]> allGroupedOrderRows,
        DateTimeOffset coverage)
    {
        DateTimeOffset? earliestTx = null;
        foreach (var orderRows in allGroupedOrderRows)
        {
            foreach (var row in orderRows)
            {
                if (row.Deleted)
                    continue;

                DateTimeOffset? txTime = row.Source switch
                {
                    "original_service_publication" or "legacy_service_publication" => row.Time("published_at"),
                    "survey_funding_receipts" => row.Time("received_at"),
                    "survey_payments" => row.Time("confirmed_at"),
                    _ => null
                };

                if (txTime.HasValue && (!earliestTx.HasValue || txTime.Value < earliestTx.Value))
                {
                    earliestTx = txTime.Value;
                }
            }
        }

        return earliestTx.HasValue && earliestTx.Value < coverage
            ? earliestTx.Value
            : coverage;
    }

    internal static PricingConfigHistoryEntry ResolveConfigForCutoff(
        IReadOnlyList<PricingConfigHistoryEntry> configs,
        DateTimeOffset cutoff,
        SurveyPricingEstimateOptions fallbackOptions)
    {
        if (configs.Count == 0)
        {
            return new PricingConfigHistoryEntry(0, "DEFAULT_CONFIG", DateTimeOffset.MinValue, fallbackOptions);
        }

        PricingConfigHistoryEntry? matched = null;
        PricingConfigHistoryEntry? earliest = null;
        foreach (var entry in configs)
        {
            if (earliest is null || entry.VersionNumber < earliest.VersionNumber)
            {
                earliest = entry;
            }

            if (entry.EffectiveFrom < cutoff &&
                (matched is null || entry.VersionNumber > matched.VersionNumber))
            {
                matched = entry;
            }
        }

        return matched ?? earliest!;
    }

    internal sealed record OrderOperatingCostBreakdown(
        decimal EstimatedManagerCommission,
        decimal EstimatedTravelAndLocalAllowance,
        decimal EstimatedReflightReserve,
        int FlightCount,
        bool IsLocalOrder);

    internal static (MonthlyOperatingCostSummary PeriodOperatingCosts, IReadOnlyList<FinancialReportMonthlyBreakdownItem> MonthlyBreakdown)
        CalculatePeriodOperatingCostsAndBreakdown(
            IReadOnlyList<FinancialHistoryRow[]> groupedOrderRows,
            FinancialReportPeriod period,
            DateTimeOffset now,
            DateTimeOffset coverage,
            string? service,
            IReadOnlyList<PricingConfigHistoryEntry> configHistory,
            SurveyPricingEstimateOptions fallbackOptions)
    {
        var result = CalculatePeriodOperatingCostsAndBreakdownWithOrders(
            groupedOrderRows, period, now, coverage, service, configHistory, fallbackOptions, reportLines: null);
        return (result.PeriodOperatingCosts, result.MonthlyBreakdown);
    }

    internal static (
        MonthlyOperatingCostSummary PeriodOperatingCosts,
        IReadOnlyList<FinancialReportMonthlyBreakdownItem> MonthlyBreakdown,
        IReadOnlyList<FinancialReportLine> EnrichedLines)
        CalculatePeriodOperatingCostsAndBreakdownWithOrders(
            IReadOnlyList<FinancialHistoryRow[]> groupedOrderRows,
            FinancialReportPeriod period,
            DateTimeOffset now,
            DateTimeOffset coverage,
            string? service,
            IReadOnlyList<PricingConfigHistoryEntry> configHistory,
            SurveyPricingEstimateOptions fallbackOptions,
            IReadOnlyList<FinancialReportLine>? reportLines)
    {
        var operatingSince = ResolveOperatingSinceUtc(groupedOrderRows, coverage);
        var subPeriods = period.GetMonthSubPeriods();
        var items = new List<FinancialReportMonthlyBreakdownItem>(subPeriods.Count);
        var monthCostResults = new List<(MonthlyOperatingCostSummary Costs, PricingConfigHistoryEntry Config, bool Started, decimal NetRevenue, decimal CancellationRetention)>(subPeriods.Count);
        var orderCostTotals = new Dictionary<Guid, OrderOperatingCostBreakdown>();

        foreach (var monthPeriod in subPeriods)
        {
            var started = monthPeriod.StartUtc <= now;
            var operating = monthPeriod.EndUtc > operatingSince;
            var chargeFixed = service is null && started && operating;
            var monthCutoff = monthPeriod.EndUtc < now ? monthPeriod.EndUtc : now;
            var resolvedConfig = ResolveConfigForCutoff(configHistory, monthCutoff, fallbackOptions);

            FinancialReportLine[] monthLines;
            if (started)
            {
                var monthActivity = monthPeriod with { EndUtc = monthCutoff };
                monthLines = groupedOrderRows
                    .Select(orderRows => Calculate(orderRows, monthActivity, coverage))
                    .Where(x => x is not null).Select(x => x!)
                    .Where(x => (service is null || x.Service == service) && x.IsRelevantToPeriod)
                    .ToArray();
            }
            else
            {
                monthLines = [];
            }

            foreach (var monthLine in monthLines)
            {
                var linePublishedTravelFee = monthLine.PublishedInPeriod ? Math.Max(0m, monthLine.TravelFee) : 0m;
                var lineIsLocal = monthLine.PublishedInPeriod &&
                    monthLine.TravelFee <= 0m &&
                    (!monthLine.DistanceKm.HasValue || monthLine.DistanceKm.Value <= resolvedConfig.Options.FreeRadiusKm);
                var lineFlights = monthLine.PublishedInPeriod
                    ? (string.Equals(monthLine.Service, "COMBO", StringComparison.OrdinalIgnoreCase) ? 2 : 1)
                    : 0;
                var lineCommission = Math.Round(
                    (monthLine.NetRevenue - linePublishedTravelFee) * resolvedConfig.Options.ManagerCommissionRate,
                    0,
                    MidpointRounding.AwayFromZero);
                var lineTravelAndLocal = linePublishedTravelFee +
                    (lineIsLocal ? resolvedConfig.Options.LocalCarFuelAllowance : 0m);
                var lineReflight = lineFlights * resolvedConfig.Options.ReflightReservePerFlight;

                if (orderCostTotals.TryGetValue(monthLine.OrderId, out var existing))
                {
                    orderCostTotals[monthLine.OrderId] = new OrderOperatingCostBreakdown(
                        EstimatedManagerCommission: existing.EstimatedManagerCommission + lineCommission,
                        EstimatedTravelAndLocalAllowance: existing.EstimatedTravelAndLocalAllowance + lineTravelAndLocal,
                        EstimatedReflightReserve: existing.EstimatedReflightReserve + lineReflight,
                        FlightCount: existing.FlightCount + lineFlights,
                        IsLocalOrder: existing.IsLocalOrder || lineIsLocal);
                }
                else
                {
                    orderCostTotals[monthLine.OrderId] = new OrderOperatingCostBreakdown(
                        EstimatedManagerCommission: lineCommission,
                        EstimatedTravelAndLocalAllowance: lineTravelAndLocal,
                        EstimatedReflightReserve: lineReflight,
                        FlightCount: lineFlights,
                        IsLocalOrder: lineIsLocal);
                }
            }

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
                resolvedConfig.VersionNumber,
                resolvedConfig.Source,
                resolvedConfig.Options,
                monthCount: chargeFixed ? 1 : 0);

            monthCostResults.Add((costs, resolvedConfig, started, netRevenue, cancellationRetention));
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

        // Display metadata uses the last started month in the period (or first month if none started yet).
        var displayMonth = monthCostResults.LastOrDefault(x => x.Started);
        if (displayMonth.Config is null)
        {
            displayMonth = monthCostResults[0];
        }

        var distinctStartedConfigVersions = monthCostResults
            .Where(x => x.Started)
            .Select(x => (x.Config.Source, x.Config.VersionNumber))
            .Distinct()
            .Count();

        var totalMonthlyFixedCost = monthCostResults.Sum(x => x.Costs.MonthlyFixedCost);
        var totalPeriodMonthCount = monthCostResults.Sum(x => x.Costs.PeriodMonthCount);
        var totalPublishedFlightCount = monthCostResults.Sum(x => x.Costs.PublishedFlightCount);
        var totalLocalPublishedOrderCount = monthCostResults.Sum(x => x.Costs.LocalPublishedOrderCount);
        var totalPublishedTravelFees = monthCostResults.Sum(x => x.Costs.PublishedTravelFees);
        var totalPureServiceNetRevenue = monthCostResults.Sum(x => x.Costs.PureServiceNetRevenue);
        var totalManagerCommission = monthCostResults.Sum(x => x.Costs.EstimatedManagerCommission);
        var totalTravelAndLocalAllowance = monthCostResults.Sum(x => x.Costs.EstimatedTravelAndLocalAllowance);
        var totalReflightReserve = monthCostResults.Sum(x => x.Costs.EstimatedReflightReserve);
        var totalOperatingCosts = monthCostResults.Sum(x => x.Costs.TotalOperatingCosts);
        var totalNetProfit = monthCostResults.Sum(x => x.Costs.EstimatedNetProfit);
        var totalIncome = monthCostResults.Sum(x => x.NetRevenue + x.CancellationRetention);
        decimal? totalMarginPercent = totalIncome > 0m
            ? Math.Round((totalNetProfit / totalIncome) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        var enrichedLines = reportLines is null
            ? Array.Empty<FinancialReportLine>()
            : reportLines.Select(line =>
                orderCostTotals.TryGetValue(line.OrderId, out var cost)
                    ? line with
                    {
                        EstimatedManagerCommission = cost.EstimatedManagerCommission,
                        EstimatedTravelAndLocalAllowance = cost.EstimatedTravelAndLocalAllowance,
                        EstimatedReflightReserve = cost.EstimatedReflightReserve,
                        FlightCount = cost.FlightCount,
                        IsLocalOrder = cost.IsLocalOrder
                    }
                    : line).ToArray();

        var sumLineCommissions = reportLines is null
            ? orderCostTotals.Values.Sum(x => x.EstimatedManagerCommission)
            : enrichedLines.Sum(x => x.EstimatedManagerCommission);
        var unallocatedCommissionAdjustment = totalManagerCommission - sumLineCommissions;

        var periodOperatingCosts = new MonthlyOperatingCostSummary(
            PricingConfigVersion: displayMonth.Config.VersionNumber,
            PricingConfigSource: displayMonth.Config.Source,
            MonthlyFixedCost: totalMonthlyFixedCost,
            ManagerCommissionRate: displayMonth.Config.Options.ManagerCommissionRate,
            LocalCarFuelAllowance: displayMonth.Config.Options.LocalCarFuelAllowance,
            ReflightReservePerFlight: displayMonth.Config.Options.ReflightReservePerFlight,
            PublishedFlightCount: totalPublishedFlightCount,
            LocalPublishedOrderCount: totalLocalPublishedOrderCount,
            PublishedTravelFees: totalPublishedTravelFees,
            PureServiceNetRevenue: totalPureServiceNetRevenue,
            EstimatedManagerCommission: totalManagerCommission,
            EstimatedTravelAndLocalAllowance: totalTravelAndLocalAllowance,
            EstimatedReflightReserve: totalReflightReserve,
            TotalOperatingCosts: totalOperatingCosts,
            EstimatedNetProfit: totalNetProfit,
            EstimatedNetProfitMarginPercent: totalMarginPercent,
            PeriodMonthCount: totalPeriodMonthCount,
            FixedCostPerMonth: displayMonth.Config.Options.MonthlyFixedCost,
            UsesMultipleConfigVersions: distinctStartedConfigVersions > 1,
            UnallocatedCommissionAdjustment: unallocatedCommissionAdjustment);

        return (periodOperatingCosts, items, enrichedLines);
    }

    public static IReadOnlyList<FinancialReportMonthlyBreakdownItem> CalculateMonthlyBreakdown(
        IReadOnlyList<FinancialHistoryRow[]> groupedOrderRows,
        FinancialReportPeriod period,
        DateTimeOffset now,
        DateTimeOffset coverage,
        string? service,
        int pricingConfigVersion,
        string pricingConfigSource,
        SurveyPricingEstimateOptions config) =>
        CalculatePeriodOperatingCostsAndBreakdown(
            groupedOrderRows,
            period,
            now,
            coverage,
            service,
            [new PricingConfigHistoryEntry(pricingConfigVersion, pricingConfigSource, DateTimeOffset.MinValue, config)],
            config).MonthlyBreakdown;

    private static decimal ReconciledReversalCash(FinancialHistoryRow reversal) =>
        reversal.Text("cash_amount") is null
            ? reversal.Money("amount")
            : reversal.Text("funding_receipt_id") is not null ? reversal.Money("cash_amount") : 0;

    private static bool IsComplaintRefund(FinancialHistoryRow row) =>
        row.Text("origin_kind") is "COMPLAINT_REFUND" or "ComplaintRefund";

    private static bool IsCancellationRefund(FinancialHistoryRow row) =>
        row.Text("origin_kind") is "CANCELLATION_RETURN" or "CancellationReturn";

    private static bool IsServiceFailureRefund(FinancialHistoryRow row) =>
        row.Text("origin_kind") is "SERVICE_FAILURE" or "ServiceFailure";

    private static bool IsOverpaymentRefund(FinancialHistoryRow row) =>
        row.Text("origin_kind") is "OVERPAYMENT" or "Overpayment";
}
