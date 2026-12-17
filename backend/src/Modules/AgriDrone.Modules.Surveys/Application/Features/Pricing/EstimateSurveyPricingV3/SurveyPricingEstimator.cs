namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;

public enum SurveyPricingPackageKind
{
    Map,
    Combo
}

public sealed record SurveyPricingEstimateResult(
    SurveyPricingPackageKind PackageKind,
    decimal DistanceKm,
    string DistanceSource,
    int? EstimatedDriveDurationMinutes,
    bool IsServiceable,
    string? OutOfRangeMessage,
    decimal PricePerPolePerService,
    decimal MinimumTripFee,
    decimal? TravelFee,
    decimal? DepositServicePart,
    decimal? DepositAmount,
    int? EstimatedPoleCount,
    decimal? EstimatedServiceFee,
    decimal? EstimatedTotalInvoice,
    decimal? EstimatedRemainingBalance,
    decimal? EstimatedManagerLabor,
    decimal? EstimatedManagerReimbursement,
    string Currency,
    string TaxAndPaymentNote);

public static class SurveyPricingEstimator
{
    public const string DefaultTaxAndPaymentNote =
        "Giá chưa bao gồm thuế VAT; phí cổng thanh toán SePay do AgriDrone chịu.";

    /// <summary>Tỷ trọng công lái xe trong đơn giá di chuyển/km (30% công lái, 70% hoàn ứng xe).</summary>
    private const decimal DriverShareOfTravelRate = 0.30m;

    /// <summary>
    /// Helper dùng chung để nhận diện gói COMBO trên toàn bộ luồng V3 (Catalogue, Submit, Snapshot Resolver, Override).
    /// </summary>
    public static bool IsComboPackage(bool? screensDisease, string? serviceCode) =>
        screensDisease == true ||
        string.Equals(serviceCode?.Trim(), "COMBO", StringComparison.OrdinalIgnoreCase);

    public static SurveyPricingPackageKind ResolvePackageKind(bool? screensDisease, string? serviceCode) =>
        IsComboPackage(screensDisease, serviceCode)
            ? SurveyPricingPackageKind.Combo
            : SurveyPricingPackageKind.Map;

    public static SurveyPricingEstimateResult Calculate(
        SurveyPricingPackageKind packageKind,
        decimal distanceKm,
        string distanceSource,
        int? estimatedDriveDurationMinutes,
        int? estimatedPoleCount,
        decimal? overrideLongDistanceSurcharge,
        SurveyPricingEstimateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var normalizedDistanceKm = Math.Max(0m, Math.Round(distanceKm, 1, MidpointRounding.AwayFromZero));
        var isCombo = packageKind == SurveyPricingPackageKind.Combo;
        var minTripFee = isCombo ? options.MinTripFeeCombo : options.MinTripFeeMap;
        var unitRateForPackage = isCombo ? options.PricePerPole * 2m : options.PricePerPole;

        if (normalizedDistanceKm > options.MaxServiceRadiusKm)
        {
            return new SurveyPricingEstimateResult(
                PackageKind: packageKind,
                DistanceKm: normalizedDistanceKm,
                DistanceSource: distanceSource,
                EstimatedDriveDurationMinutes: estimatedDriveDurationMinutes,
                IsServiceable: false,
                OutOfRangeMessage:
                    $"Khoảng cách {normalizedDistanceKm:0.#} km vượt bán kính phục vụ tự động ({options.MaxServiceRadiusKm:0.#} km). Vui lòng liên hệ báo giá riêng.",
                PricePerPolePerService: options.PricePerPole,
                MinimumTripFee: minTripFee,
                TravelFee: null,
                DepositServicePart: null,
                DepositAmount: null,
                EstimatedPoleCount: estimatedPoleCount,
                EstimatedServiceFee: null,
                EstimatedTotalInvoice: null,
                EstimatedRemainingBalance: null,
                EstimatedManagerLabor: null,
                EstimatedManagerReimbursement: null,
                Currency: "VND",
                TaxAndPaymentNote: DefaultTaxAndPaymentNote);
        }

        var billableKm = Math.Max(0m, normalizedDistanceKm - options.FreeRadiusKm);
        var appliesLongDistance = normalizedDistanceKm > options.LongDistanceThresholdKm;
        var longDistanceSurcharge = appliesLongDistance
            ? Math.Max(0m, overrideLongDistanceSurcharge ?? options.LongDistanceSurcharge)
            : 0m;

        var billableTravel = normalizedDistanceKm <= options.FreeRadiusKm
            ? 0m
            : RoundWholeVnd(billableKm * options.TravelRatePerKm);
        var driverAllowance = normalizedDistanceKm <= options.FreeRadiusKm
            ? 0m
            : RoundWholeVnd(billableTravel * DriverShareOfTravelRate);
        var vehiclePart = billableTravel - driverAllowance;
        var rawVehicleReimbursement = normalizedDistanceKm <= options.FreeRadiusKm
            ? options.LocalCarFuelAllowance
            : vehiclePart;

        var travelFee = normalizedDistanceKm <= options.FreeRadiusKm
            ? 0m
            : billableTravel + RoundWholeVnd(longDistanceSurcharge);

        var depositServicePart = RoundWholeVnd(minTripFee * options.DepositRateOnFloor);
        var depositAmount = travelFee + depositServicePart;

        var estimatedServiceFee = estimatedPoleCount.HasValue && estimatedPoleCount.Value > 0
            ? Math.Max(minTripFee, estimatedPoleCount.Value * unitRateForPackage)
            : minTripFee;

        var estimatedTotalInvoice = estimatedServiceFee + travelFee;
        var estimatedRemainingBalance = Math.Max(0m, estimatedTotalInvoice - depositAmount);

        var managerServiceCommission = RoundWholeVnd(estimatedServiceFee * options.ManagerCommissionRate);
        var estimatedManagerLabor = managerServiceCommission + driverAllowance;
        var estimatedManagerReimbursement = RoundWholeVnd(rawVehicleReimbursement) + RoundWholeVnd(longDistanceSurcharge);

        return new SurveyPricingEstimateResult(
            PackageKind: packageKind,
            DistanceKm: normalizedDistanceKm,
            DistanceSource: distanceSource,
            EstimatedDriveDurationMinutes: estimatedDriveDurationMinutes,
            IsServiceable: true,
            OutOfRangeMessage: null,
            PricePerPolePerService: options.PricePerPole,
            MinimumTripFee: minTripFee,
            TravelFee: travelFee,
            DepositServicePart: depositServicePart,
            DepositAmount: depositAmount,
            EstimatedPoleCount: estimatedPoleCount,
            EstimatedServiceFee: estimatedServiceFee,
            EstimatedTotalInvoice: estimatedTotalInvoice,
            EstimatedRemainingBalance: estimatedRemainingBalance,
            EstimatedManagerLabor: estimatedManagerLabor,
            EstimatedManagerReimbursement: estimatedManagerReimbursement,
            Currency: "VND",
            TaxAndPaymentNote: DefaultTaxAndPaymentNote);
    }

    private static decimal RoundWholeVnd(decimal amount) =>
        Math.Round(amount, 0, MidpointRounding.AwayFromZero);
}
