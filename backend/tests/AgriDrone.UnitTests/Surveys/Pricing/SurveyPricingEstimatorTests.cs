using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using Xunit;

namespace AgriDrone.UnitTests.Surveys.Pricing;

public sealed class SurveyPricingEstimatorTests
{
    private static readonly SurveyPricingEstimateOptions DefaultOptions = new();

    [Theory]
    [InlineData(SurveyPricingPackageKind.Map, 20, 100, 2_260_000, 0, 2_260_000, 678_000, 1_582_000, 226_000, 150_000)]
    [InlineData(SurveyPricingPackageKind.Map, 20, 300, 2_550_000, 0, 2_550_000, 678_000, 1_872_000, 255_000, 150_000)]
    [InlineData(SurveyPricingPackageKind.Combo, 45, 100, 4_520_000, 250_000, 4_770_000, 1_606_000, 3_164_000, 527_000, 175_000)]
    [InlineData(SurveyPricingPackageKind.Combo, 60, 300, 5_100_000, 400_000, 5_500_000, 1_756_000, 3_744_000, 630_000, 280_000)]
    [InlineData(SurveyPricingPackageKind.Combo, 160, 400, 6_800_000, 1_800_000, 8_600_000, 3_156_000, 5_444_000, 1_100_000, 1_380_000)]
    [InlineData(SurveyPricingPackageKind.Combo, 320, 350, 5_950_000, 3_400_000, 9_350_000, 4_756_000, 4_594_000, 1_495_000, 2_500_000)]
    public void CalculateMatchesFinalizedPricingModelScenarios(
        SurveyPricingPackageKind packageKind,
        decimal distanceKm,
        int poles,
        decimal expectedServiceFee,
        decimal expectedTravelFee,
        decimal expectedTotal,
        decimal expectedDeposit,
        decimal expectedBalance,
        decimal expectedManagerLabor,
        decimal expectedManagerReimbursement)
    {
        var result = SurveyPricingEstimator.Calculate(
            packageKind,
            distanceKm,
            "GEOAPIFY",
            estimatedDriveDurationMinutes: 60,
            estimatedPoleCount: poles,
            overrideLongDistanceSurcharge: null,
            DefaultOptions);

        Assert.True(result.IsServiceable);
        Assert.Equal(expectedServiceFee, result.EstimatedServiceFee);
        Assert.Equal(expectedTravelFee, result.TravelFee);
        Assert.Equal(expectedTotal, result.EstimatedTotalInvoice);
        Assert.Equal(expectedDeposit, result.DepositAmount);
        Assert.Equal(expectedBalance, result.EstimatedRemainingBalance);
        Assert.Equal(expectedManagerLabor, result.EstimatedManagerLabor);
        Assert.Equal(expectedManagerReimbursement, result.EstimatedManagerReimbursement);
        Assert.True(result.DepositAmount < result.EstimatedTotalInvoice);
    }

    [Fact]
    public void CalculateReturnsNotServiceableWhenDistanceExceeds400Km()
    {
        var result = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Combo,
            1_700m,
            "GEOAPIFY",
            estimatedDriveDurationMinutes: 1_500,
            estimatedPoleCount: 300,
            overrideLongDistanceSurcharge: null,
            DefaultOptions);

        Assert.False(result.IsServiceable);
        Assert.NotNull(result.OutOfRangeMessage);
        Assert.Null(result.TravelFee);
        Assert.Null(result.DepositAmount);
        Assert.Null(result.EstimatedTotalInvoice);
    }

    [Fact]
    public void CalculateDepositNeverDependsOnEstimatedPoleCount()
    {
        var smallFarm = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Combo, 60m, "GEOAPIFY", 60, 50, null, DefaultOptions);
        var giantFarm = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Combo, 60m, "GEOAPIFY", 60, 2_000, null, DefaultOptions);

        Assert.Equal(smallFarm.DepositAmount, giantFarm.DepositAmount);
        Assert.Equal(1_756_000m, smallFarm.DepositAmount);
    }

    [Fact]
    public void CalculateSupportsDemo1To100ScaleWithoutRoundingDistortion()
    {
        var demoOptions = new SurveyPricingEstimateOptions
        {
            PricePerPole = 85m,
            MinTripFeeMap = 22_600m,
            MinTripFeeCombo = 45_200m,
            TravelRatePerKm = 100m,
            LongDistanceSurcharge = 4_000m,
            LocalCarFuelAllowance = 1_500m
        };

        var result = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Combo, 60m, "GEOAPIFY", 60, 300, null, demoOptions);

        Assert.Equal(51_000m, result.EstimatedServiceFee);
        Assert.Equal(4_000m, result.TravelFee);
        Assert.Equal(55_000m, result.EstimatedTotalInvoice);
        Assert.Equal(17_560m, result.DepositAmount);
        Assert.Equal(37_440m, result.EstimatedRemainingBalance);
    }

    [Fact]
    public void CalculateRejectsFallbackHaversineDistanceOver400Km()
    {
        var result = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Map,
            400.1m,
            "FALLBACK_HAVERSINE",
            estimatedDriveDurationMinutes: null,
            estimatedPoleCount: 300,
            overrideLongDistanceSurcharge: null,
            DefaultOptions);

        Assert.False(result.IsServiceable);
        Assert.Equal("FALLBACK_HAVERSINE", result.DistanceSource);
        Assert.Null(result.DepositAmount);
        Assert.Null(result.TravelFee);
    }

    [Fact]
    public void CalculateAllowsExactly400KmBoundary()
    {
        var result = SurveyPricingEstimator.Calculate(
            SurveyPricingPackageKind.Map,
            400.0m,
            "FALLBACK_HAVERSINE",
            estimatedDriveDurationMinutes: null,
            estimatedPoleCount: 300,
            overrideLongDistanceSurcharge: null,
            DefaultOptions);

        Assert.True(result.IsServiceable);
        Assert.Equal(4_200_000m, result.TravelFee);
        Assert.Equal(4_878_000m, result.DepositAmount);
    }
}

