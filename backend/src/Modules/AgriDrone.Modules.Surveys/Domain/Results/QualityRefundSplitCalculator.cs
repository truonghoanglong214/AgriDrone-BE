namespace AgriDrone.Modules.Surveys.Domain;

public sealed record QualityRefundServicePartBreakdown(
    string ServicePart,
    int TotalPoles,
    int ReportedErrorPoles,
    int ConfirmedErrorPoles,
    decimal ErrorRatioPercent,
    string Tier,
    decimal ServiceFee,
    decimal SuggestedRefund,
    bool RecommendReflight,
    bool InvalidatesPart);

public sealed record QualityRefundSplitBreakdown(
    bool IsCombo,
    bool IsManagerVerified,
    QualityRefundServicePartBreakdown MapPart,
    QualityRefundServicePartBreakdown? HealthPart,
    decimal TravelFee,
    decimal SuggestedTravelRefund,
    bool EntireOrderInvalidated,
    decimal AvailableRefundCap,
    decimal SuggestedTotalRefund);

/// <summary>
/// Tính toán tách mức hoàn tiền khiếu nại chất lượng theo đúng phần dịch vụ bị lỗi (MAP / Khảo sát sức khỏe)
/// và 3 mức tỷ lệ trụ sai (Mức 1: 0 &lt; k &lt;= 20%, Mức 2: 20% &lt; k &lt; 50%, Mức 3: k &gt;= 50%).
/// Phí di chuyển T(d) chỉ hoàn 100% khi toàn bộ đơn hàng vô hiệu ở Mức 3 (trắng tay).
/// </summary>
public static class QualityRefundSplitCalculator
{
    public const string ServicePartMap = "MAP";
    public const string ServicePartPlantHealth = "PLANT_HEALTH";

    public const string TierNone = "NONE";
    public const string TierLevel1Partial = "LEVEL_1_PARTIAL";
    public const string TierLevel2ReflightOrPartial = "LEVEL_2_REFLIGHT_OR_PARTIAL";
    public const string TierLevel3FullPart = "LEVEL_3_FULL_PART";

    public static QualityRefundSplitBreakdown Calculate(
        bool isCombo,
        int mapTotalPoles,
        int? healthTotalPoles,
        decimal pricePerPole,
        decimal? mappingPricePerPole,
        decimal? plantHealthPricePerPole,
        decimal invoiceTotalAmount,
        decimal travelFee,
        decimal availableRefundCap,
        IReadOnlyList<ReportedPoleIssue> reportedIssues,
        IReadOnlyList<VerifiedPoleIssue>? managerFindings)
    {
        var normalizedTravelFee = Math.Max(0m, travelFee);
        var normalizedCap = Math.Max(0m, availableRefundCap);
        var totalServiceFee = Math.Max(0m, invoiceTotalAmount - normalizedTravelFee);

        var (mapServiceFee, healthServiceFee) = SplitServiceFees(
            isCombo,
            mapTotalPoles,
            healthTotalPoles ?? 0,
            pricePerPole,
            mappingPricePerPole,
            plantHealthPricePerPole,
            totalServiceFee);

        var issueTypeByPole = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var reportedMapCount = 0;
        var reportedHealthCount = 0;

        foreach (var issue in reportedIssues)
        {
            var poleCode = issue.PoleCode.Trim();
            issueTypeByPole[poleCode] = issue.IssueType;
            if (IsMapIssue(issue.IssueType))
            {
                reportedMapCount++;
            }
            else if (IsHealthIssue(issue.IssueType))
            {
                reportedHealthCount++;
            }
        }

        var isVerified = managerFindings is not null;
        var confirmedMapCount = 0;
        var confirmedHealthCount = 0;

        if (managerFindings is not null)
        {
            foreach (var finding in managerFindings)
            {
                if (!finding.ConfirmedError)
                {
                    continue;
                }

                if (!issueTypeByPole.TryGetValue(finding.PoleCode.Trim(), out var issueType))
                {
                    continue;
                }

                if (IsMapIssue(issueType))
                {
                    confirmedMapCount++;
                }
                else if (IsHealthIssue(issueType))
                {
                    confirmedHealthCount++;
                }
            }
        }

        var mapPart = EvaluatePart(
            ServicePartMap,
            mapTotalPoles,
            reportedMapCount,
            confirmedMapCount,
            mapServiceFee,
            isVerified);

        QualityRefundServicePartBreakdown? healthPart = isCombo
            ? EvaluatePart(
                ServicePartPlantHealth,
                healthTotalPoles ?? 0,
                reportedHealthCount,
                confirmedHealthCount,
                healthServiceFee,
                isVerified)
            : null;

        var entireOrderInvalidated = isVerified && (isCombo
            ? (healthPart is { TotalPoles: > 0 }
                ? mapPart.InvalidatesPart && healthPart.InvalidatesPart
                : mapPart.InvalidatesPart)
            : mapPart.InvalidatesPart);

        var suggestedTravelRefund = entireOrderInvalidated ? normalizedTravelFee : 0m;
        var rawSuggestedTotal = mapPart.SuggestedRefund + (healthPart?.SuggestedRefund ?? 0m) + suggestedTravelRefund;
        var suggestedTotalRefund = Math.Min(normalizedCap, rawSuggestedTotal);

        return new QualityRefundSplitBreakdown(
            IsCombo: isCombo,
            IsManagerVerified: isVerified,
            MapPart: mapPart,
            HealthPart: healthPart,
            TravelFee: normalizedTravelFee,
            SuggestedTravelRefund: suggestedTravelRefund,
            EntireOrderInvalidated: entireOrderInvalidated,
            AvailableRefundCap: normalizedCap,
            SuggestedTotalRefund: suggestedTotalRefund);
    }

    private static (decimal MapFee, decimal HealthFee) SplitServiceFees(
        bool isCombo,
        int mapTotalPoles,
        int healthTotalPoles,
        decimal pricePerPole,
        decimal? mappingPricePerPole,
        decimal? plantHealthPricePerPole,
        decimal totalServiceFee)
    {
        if (!isCombo || totalServiceFee <= 0m)
        {
            return (totalServiceFee, 0m);
        }

        var mapRate = mappingPricePerPole ?? Math.Round(pricePerPole / 2m, 0, MidpointRounding.AwayFromZero);
        var healthRate = plantHealthPricePerPole ?? Math.Max(0m, pricePerPole - mapRate);

        var rawMap = Math.Max(0, mapTotalPoles) * Math.Max(0m, mapRate);
        var rawHealth = Math.Max(0, healthTotalPoles) * Math.Max(0m, healthRate);
        var rawSum = rawMap + rawHealth;

        if (rawSum <= 0m)
        {
            return (0m, 0m);
        }

        if (rawHealth <= 0m)
        {
            return (totalServiceFee, 0m);
        }

        if (rawMap <= 0m)
        {
            return (0m, totalServiceFee);
        }

        if (totalServiceFee == rawSum)
        {
            return (rawMap, rawHealth);
        }

        // Trường hợp vườn nhỏ chạm phí sàn gói COMBO: phân bổ tỷ lệ theo doanh thu thô từng phần (trụ MAP == trụ Bệnh -> chia 50/50 đúng bằng phí sàn mỗi lượt).
        var allocatedMap = Math.Round(totalServiceFee * rawMap / rawSum, 0, MidpointRounding.AwayFromZero);
        allocatedMap = Math.Clamp(allocatedMap, 0m, totalServiceFee);
        var allocatedHealth = totalServiceFee - allocatedMap;
        return (allocatedMap, allocatedHealth);
    }

    private static QualityRefundServicePartBreakdown EvaluatePart(
        string servicePart,
        int totalPoles,
        int reportedErrorPoles,
        int confirmedErrorPoles,
        decimal serviceFee,
        bool isVerified)
    {
        var safeTotalPoles = Math.Max(0, totalPoles);
        var safeServiceFee = Math.Max(0m, serviceFee);

        if (!isVerified || confirmedErrorPoles <= 0 || safeTotalPoles <= 0 || safeServiceFee <= 0m)
        {
            return new QualityRefundServicePartBreakdown(
                ServicePart: servicePart,
                TotalPoles: safeTotalPoles,
                ReportedErrorPoles: reportedErrorPoles,
                ConfirmedErrorPoles: confirmedErrorPoles,
                ErrorRatioPercent: 0m,
                Tier: TierNone,
                ServiceFee: safeServiceFee,
                SuggestedRefund: 0m,
                RecommendReflight: false,
                InvalidatesPart: false);
        }

        var ratio = Math.Min(1m, (decimal)confirmedErrorPoles / safeTotalPoles);
        var ratioPercent = Math.Round(ratio * 100m, 2, MidpointRounding.AwayFromZero);

        if (ratio >= 0.50m)
        {
            return new QualityRefundServicePartBreakdown(
                ServicePart: servicePart,
                TotalPoles: safeTotalPoles,
                ReportedErrorPoles: reportedErrorPoles,
                ConfirmedErrorPoles: confirmedErrorPoles,
                ErrorRatioPercent: ratioPercent,
                Tier: TierLevel3FullPart,
                ServiceFee: safeServiceFee,
                SuggestedRefund: safeServiceFee,
                RecommendReflight: true,
                InvalidatesPart: true);
        }

        var proportionalAmount = Math.Round(ratio * safeServiceFee, 0, MidpointRounding.AwayFromZero);
        if (proportionalAmount <= 0m)
        {
            proportionalAmount = 1m;
        }

        var isLevel2 = ratio > 0.20m;
        return new QualityRefundServicePartBreakdown(
            ServicePart: servicePart,
            TotalPoles: safeTotalPoles,
            ReportedErrorPoles: reportedErrorPoles,
            ConfirmedErrorPoles: confirmedErrorPoles,
            ErrorRatioPercent: ratioPercent,
            Tier: isLevel2 ? TierLevel2ReflightOrPartial : TierLevel1Partial,
            ServiceFee: safeServiceFee,
            SuggestedRefund: proportionalAmount,
            RecommendReflight: isLevel2,
            InvalidatesPart: false);
    }

    private static bool IsMapIssue(string issueType) =>
        string.Equals(issueType, "WRONG_POLE", StringComparison.OrdinalIgnoreCase);

    private static bool IsHealthIssue(string issueType) =>
        string.Equals(issueType, "FALSE_POSITIVE", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(issueType, "FALSE_NEGATIVE", StringComparison.OrdinalIgnoreCase);
}

