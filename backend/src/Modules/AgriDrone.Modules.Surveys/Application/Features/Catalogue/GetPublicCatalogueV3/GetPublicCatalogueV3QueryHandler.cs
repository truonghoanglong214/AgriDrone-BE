using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.SharedKernel.Application;
using MediatR;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Application.Features.Catalogue.GetPublicCatalogueV3;

internal sealed class GetPublicCatalogueV3QueryHandler(
    ISurveyCatalogueQueries catalogueQueries,
    TimeProvider timeProvider,
    ISurveyPricingConfigRepository? pricingConfigRepository = null,
    IOptions<SurveyPricingEstimateOptions>? fallbackPricingOptions = null)
    : IRequestHandler<GetPublicCatalogueV3Query, Result<PublicCatalogueV3Response?>>
{
    public async Task<Result<PublicCatalogueV3Response?>> Handle(
        GetPublicCatalogueV3Query request,
        CancellationToken cancellationToken)
    {
        var evaluatedAt = timeProvider.GetUtcNow();
        var result = await catalogueQueries.GetPublicCatalogueV3Async(
            evaluatedAt,
            cancellationToken);

        if (result is null)
        {
            return Result.Success<PublicCatalogueV3Response?>(null);
        }

        if (pricingConfigRepository is null && fallbackPricingOptions is null)
        {
            return Result.Success<PublicCatalogueV3Response?>(new PublicCatalogueV3Response(
                EvaluatedAt: result.EvaluatedAt,
                IsBookable: result.IsBookable,
                PolicySummary: new PublicPolicySummaryResponse(
                    result.PolicySummary.BundleVersionId,
                    result.PolicySummary.BundleVersionNumber,
                    result.PolicySummary.PolicyFingerprint,
                    result.PolicySummary.PricingCurrency,
                    result.PolicySummary.ClaimWindowDays,
                    result.PolicySummary.ClaimTimeZoneId,
                    result.PolicySummary.ExcludeNoticeDate,
                    result.PolicySummary.RefundableBeforeCapture,
                    result.PolicySummary.RetainDepositAfterCapture,
                    result.PolicySummary.AllowedFreeNoShowReschedules,
                    result.PolicySummary.OwnerCancellationCutoffHours),
                SharedDeposit: new PublicSharedDepositResponse(
                    result.SharedDeposit.DepositPolicyId,
                    result.SharedDeposit.VersionNumber,
                    result.SharedDeposit.Amount,
                    result.SharedDeposit.Currency),
                Services: result.Services.Select(s => new PublicServiceItemResponse(
                    s.SurveyServiceId,
                    s.Code,
                    s.RevisionId,
                    s.RevisionVersionNumber,
                    s.Name,
                    s.Description,
                    s.MapsPoles,
                    s.ScreensDisease,
                    s.PriceVersionId,
                    s.PriceVersionNumber,
                    s.PricePerPole,
                    s.Currency,
                    s.PreliminaryLimitations,
                    s.MappingPricePerPole,
                    s.PlantHealthPricePerPole)).ToArray()));
        }

        var activePricing = pricingConfigRepository is not null
            ? await pricingConfigRepository.GetLatestAsync(cancellationToken)
            : null;
        var opts = activePricing is not null
            ? SurveyPricingConfigResponse.ToEstimateOptions(activePricing)
            : fallbackPricingOptions?.Value ?? new SurveyPricingEstimateOptions();

        var mapDepositFloor = Math.Round(opts.MinTripFeeMap * opts.DepositRateOnFloor, 0, MidpointRounding.AwayFromZero);
        var comboDepositFloor = Math.Round(opts.MinTripFeeCombo * opts.DepositRateOnFloor, 0, MidpointRounding.AwayFromZero);

        var response = new PublicCatalogueV3Response(
            EvaluatedAt: result.EvaluatedAt,
            IsBookable: result.IsBookable,
            PolicySummary: new PublicPolicySummaryResponse(
                result.PolicySummary.BundleVersionId,
                result.PolicySummary.BundleVersionNumber,
                result.PolicySummary.PolicyFingerprint,
                result.PolicySummary.PricingCurrency,
                ClaimWindowDays: opts.RawImageRetentionDays,
                result.PolicySummary.ClaimTimeZoneId,
                result.PolicySummary.ExcludeNoticeDate,
                result.PolicySummary.RefundableBeforeCapture,
                result.PolicySummary.RetainDepositAfterCapture,
                result.PolicySummary.AllowedFreeNoShowReschedules,
                OwnerCancellationCutoffHours: opts.CancellationCutoffHours,
                HealthClaimWindowDays: opts.HealthClaimWindowDays,
                MapClaimWindowDays: opts.MapClaimWindowDays,
                RawImageRetentionDays: opts.RawImageRetentionDays,
                ReflightScheduleWindowDays: opts.ReflightScheduleWindowDays),
            SharedDeposit: new PublicSharedDepositResponse(
                result.SharedDeposit.DepositPolicyId,
                activePricing?.VersionNumber ?? result.SharedDeposit.VersionNumber,
                Amount: mapDepositFloor,
                result.SharedDeposit.Currency),
            Services: result.Services.Select(s =>
            {
                var isCombo = s.ScreensDisease || string.Equals(s.Code, "COMBO", StringComparison.OrdinalIgnoreCase);
                var effectivePricePerPole = isCombo ? opts.PricePerPole * 2m : opts.PricePerPole;
                var minTripFee = isCombo ? opts.MinTripFeeCombo : opts.MinTripFeeMap;
                var depositFloorPart = isCombo ? comboDepositFloor : mapDepositFloor;

                return new PublicServiceItemResponse(
                    s.SurveyServiceId,
                    s.Code,
                    s.RevisionId,
                    s.RevisionVersionNumber,
                    s.Name,
                    s.Description,
                    s.MapsPoles,
                    s.ScreensDisease,
                    s.PriceVersionId,
                    s.PriceVersionNumber,
                    PricePerPole: effectivePricePerPole,
                    s.Currency,
                    s.PreliminaryLimitations,
                    MappingPricePerPole: isCombo ? opts.PricePerPole : null,
                    PlantHealthPricePerPole: isCombo ? opts.PricePerPole : null,
                    MinimumTripFee: minTripFee,
                    DepositFloorPart: depositFloorPart);
            }).ToArray(),
            PricingConfig: new PublicPricingConfigSummaryResponse(
                ConfigId: activePricing?.Id,
                VersionNumber: activePricing?.VersionNumber ?? 0,
                Source: activePricing is not null ? "DATABASE" : "DEFAULT_CONFIG",
                HubLatitude: opts.HubLatitude,
                HubLongitude: opts.HubLongitude,
                PricePerPolePerService: opts.PricePerPole,
                MinTripFeeMap: opts.MinTripFeeMap,
                MinTripFeeCombo: opts.MinTripFeeCombo,
                DepositRateOnFloor: opts.DepositRateOnFloor,
                FreeRadiusKm: opts.FreeRadiusKm,
                TravelRatePerKm: opts.TravelRatePerKm,
                LongDistanceThresholdKm: opts.LongDistanceThresholdKm,
                LongDistanceSurcharge: opts.LongDistanceSurcharge,
                MaxServiceRadiusKm: opts.MaxServiceRadiusKm,
                CancellationCutoffHours: opts.CancellationCutoffHours,
                HealthClaimWindowDays: opts.HealthClaimWindowDays,
                MapClaimWindowDays: opts.MapClaimWindowDays,
                RawImageRetentionDays: opts.RawImageRetentionDays,
                ReflightScheduleWindowDays: opts.ReflightScheduleWindowDays,
                Currency: "VND",
                TaxAndPaymentNote: SurveyPricingEstimator.DefaultTaxAndPaymentNote));

        return Result.Success<PublicCatalogueV3Response?>(response);
    }
}
