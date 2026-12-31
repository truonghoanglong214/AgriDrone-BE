using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.SearchFarmAddressV3;

public sealed record SearchFarmAddressV3Query(
    string? Query,
    int Limit = 5) : IRequest<Result<IReadOnlyList<GeocodeSuggestion>>>;

