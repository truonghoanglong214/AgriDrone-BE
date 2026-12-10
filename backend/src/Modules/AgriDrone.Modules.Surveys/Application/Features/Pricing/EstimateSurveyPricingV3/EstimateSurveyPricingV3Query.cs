using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.SharedKernel.Application;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;

public sealed record EstimateSurveyPricingV3Query(
    SurveyPricingPackageKind PackageKind,
    double DestinationLatitude,
    double DestinationLongitude,
    int? EstimatedPoleCount = null,
    decimal? OverrideDistanceKm = null,
    decimal? OverrideLongDistanceSurcharge = null) : IRequest<Result<SurveyPricingEstimateResult>>;

internal sealed class EstimateSurveyPricingV3QueryValidator : AbstractValidator<EstimateSurveyPricingV3Query>
{
    public EstimateSurveyPricingV3QueryValidator()
    {
        RuleFor(x => x.PackageKind).IsInEnum();
        RuleFor(x => x.DestinationLatitude).InclusiveBetween(-90.0, 90.0);
        RuleFor(x => x.DestinationLongitude).InclusiveBetween(-180.0, 180.0);
        RuleFor(x => x.EstimatedPoleCount)
            .InclusiveBetween(1, 1_000_000)
            .When(x => x.EstimatedPoleCount.HasValue);
        RuleFor(x => x.OverrideDistanceKm)
            .InclusiveBetween(0m, 5_000m)
            .When(x => x.OverrideDistanceKm.HasValue);
        RuleFor(x => x.OverrideLongDistanceSurcharge)
            .InclusiveBetween(0m, 50_000_000m)
            .When(x => x.OverrideLongDistanceSurcharge.HasValue);
    }
}

internal sealed class EstimateSurveyPricingV3QueryHandler(
    IDrivingDistanceService drivingDistanceService,
    ISurveyPricingConfigRepository pricingConfigRepository,
    IOptions<SurveyPricingEstimateOptions> fallbackOptions)
    : IRequestHandler<EstimateSurveyPricingV3Query, Result<SurveyPricingEstimateResult>>
{
    public async Task<Result<SurveyPricingEstimateResult>> Handle(
        EstimateSurveyPricingV3Query request,
        CancellationToken cancellationToken)
    {
        var activeConfig = await pricingConfigRepository.GetLatestAsync(cancellationToken);
        var pricingOptions = activeConfig is not null
            ? SurveyPricingConfigResponse.ToEstimateOptions(activeConfig)
            : fallbackOptions.Value;

        DrivingDistanceResult distance;
        if (request.OverrideDistanceKm.HasValue)
        {
            distance = new DrivingDistanceResult(
                Math.Round(request.OverrideDistanceKm.Value, 1, MidpointRounding.AwayFromZero),
                "MANUAL_OVERRIDE",
                null);
        }
        else
        {
            distance = await drivingDistanceService.CalculateCarDistanceKmAsync(
                pricingOptions.HubLatitude,
                pricingOptions.HubLongitude,
                request.DestinationLatitude,
                request.DestinationLongitude,
                cancellationToken);
        }

        var estimate = SurveyPricingEstimator.Calculate(
            request.PackageKind,
            distance.DistanceKm,
            distance.Source,
            distance.EstimatedDurationMinutes,
            request.EstimatedPoleCount,
            request.OverrideLongDistanceSurcharge,
            pricingOptions);

        return Result.Success(estimate);
    }
}

