using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using MediatR;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;

public sealed record GetSurveyPricingConfigQuery : IRequest<Result<SurveyPricingConfigResponse>>;

public sealed record GetSurveyPricingConfigHistoryQuery(int Limit = 20)
    : IRequest<Result<IReadOnlyList<SurveyPricingConfigResponse>>>;

public sealed record GetServicePricingConfigQuery : IRequest<Result<ServicePricingSectionResponse>>;

public sealed record GetTravelPricingConfigQuery : IRequest<Result<TravelPricingSectionResponse>>;

public sealed record GetOperationalWindowsConfigQuery : IRequest<Result<OperationalWindowsSectionResponse>>;

public sealed record GetOperatingCostsConfigQuery : IRequest<Result<OperatingCostsSectionResponse>>;

internal sealed class GetSurveyPricingConfigQueryHandler(
    ISurveyPricingConfigRepository repository,
    IOptions<SurveyPricingEstimateOptions> fallbackOptions,
    ISurveyPricingConfigActorLookup? actorLookup = null)
    : IRequestHandler<GetSurveyPricingConfigQuery, Result<SurveyPricingConfigResponse>>,
      IRequestHandler<GetServicePricingConfigQuery, Result<ServicePricingSectionResponse>>,
      IRequestHandler<GetTravelPricingConfigQuery, Result<TravelPricingSectionResponse>>,
      IRequestHandler<GetOperationalWindowsConfigQuery, Result<OperationalWindowsSectionResponse>>,
      IRequestHandler<GetOperatingCostsConfigQuery, Result<OperatingCostsSectionResponse>>
{
    public async Task<Result<SurveyPricingConfigResponse>> Handle(
        GetSurveyPricingConfigQuery request,
        CancellationToken cancellationToken)
    {
        var full = await LoadCurrentAsync(cancellationToken);
        return Result.Success(full);
    }

    public async Task<Result<ServicePricingSectionResponse>> Handle(
        GetServicePricingConfigQuery request,
        CancellationToken cancellationToken)
    {
        var full = await LoadCurrentAsync(cancellationToken);
        var sectionAudit = await repository.GetLatestBySectionAsync(
            SurveyPricingConfig.SectionServicePricing,
            cancellationToken);
        return Result.Success(ServicePricingSectionResponse.FromFull(full, sectionAudit));
    }

    public async Task<Result<TravelPricingSectionResponse>> Handle(
        GetTravelPricingConfigQuery request,
        CancellationToken cancellationToken)
    {
        var full = await LoadCurrentAsync(cancellationToken);
        var sectionAudit = await repository.GetLatestBySectionAsync(
            SurveyPricingConfig.SectionTravel,
            cancellationToken);
        return Result.Success(TravelPricingSectionResponse.FromFull(full, sectionAudit));
    }

    public async Task<Result<OperationalWindowsSectionResponse>> Handle(
        GetOperationalWindowsConfigQuery request,
        CancellationToken cancellationToken)
    {
        var full = await LoadCurrentAsync(cancellationToken);
        var sectionAudit = await repository.GetLatestBySectionAsync(
            SurveyPricingConfig.SectionOperationalWindows,
            cancellationToken);
        return Result.Success(OperationalWindowsSectionResponse.FromFull(full, sectionAudit));
    }

    public async Task<Result<OperatingCostsSectionResponse>> Handle(
        GetOperatingCostsConfigQuery request,
        CancellationToken cancellationToken)
    {
        var full = await LoadCurrentAsync(cancellationToken);
        var sectionAudit = await repository.GetLatestBySectionAsync(
            SurveyPricingConfig.SectionOperatingCosts,
            cancellationToken);
        return Result.Success(OperatingCostsSectionResponse.FromFull(full, sectionAudit));
    }

    private async Task<SurveyPricingConfigResponse> LoadCurrentAsync(CancellationToken cancellationToken)
    {
        var active = await repository.GetLatestAsync(cancellationToken);
        if (active is null)
        {
            return SurveyPricingConfigResponse.FromDefaults(fallbackOptions.Value);
        }

        string? createdByName = null;
        if (actorLookup is not null)
        {
            var names = await actorLookup.GetDisplayNamesAsync([active.CreatedBy], cancellationToken);
            names.TryGetValue(active.CreatedBy, out createdByName);
        }

        return SurveyPricingConfigResponse.FromEntity(active, createdByName);
    }
}

internal sealed class GetSurveyPricingConfigHistoryQueryHandler(
    ISurveyPricingConfigRepository repository,
    ISurveyPricingConfigActorLookup? actorLookup = null)
    : IRequestHandler<GetSurveyPricingConfigHistoryQuery, Result<IReadOnlyList<SurveyPricingConfigResponse>>>
{
    public async Task<Result<IReadOnlyList<SurveyPricingConfigResponse>>> Handle(
        GetSurveyPricingConfigHistoryQuery request,
        CancellationToken cancellationToken)
    {
        var rows = await repository.GetHistoryAsync(request.Limit, cancellationToken);
        IReadOnlyDictionary<Guid, string> displayNames = new Dictionary<Guid, string>();
        if (actorLookup is not null && rows.Count > 0)
        {
            var actorIds = rows.Select(r => r.CreatedBy).Distinct().ToArray();
            displayNames = await actorLookup.GetDisplayNamesAsync(actorIds, cancellationToken);
        }

        IReadOnlyList<SurveyPricingConfigResponse> mapped = rows
            .Select(row =>
            {
                displayNames.TryGetValue(row.CreatedBy, out var actorName);
                return SurveyPricingConfigResponse.FromEntity(row, actorName);
            })
            .ToArray();
        return Result.Success(mapped);
    }
}
