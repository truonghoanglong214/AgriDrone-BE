using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.SearchFarmAddressV3;

internal sealed class SearchFarmAddressV3QueryHandler(
    IAddressGeocodingService addressGeocodingService)
    : IRequestHandler<SearchFarmAddressV3Query, Result<IReadOnlyList<GeocodeSuggestion>>>
{
    public async Task<Result<IReadOnlyList<GeocodeSuggestion>>> Handle(
        SearchFarmAddressV3Query request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query) || request.Query.Trim().Length < 2)
        {
            return Result.Success<IReadOnlyList<GeocodeSuggestion>>([]);
        }

        var suggestions = await addressGeocodingService.SearchVietnamAsync(
            request.Query,
            request.Limit,
            cancellationToken);

        return Result.Success(suggestions);
    }
}

