using AgriDrone.Api.Contracts.Surveys.Catalogue;
using AgriDrone.Modules.Surveys.Application.Features.Catalogue.GetSurveyServicePriceHistory;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers;

[ApiController]
[Route("api/system-admin/survey-services")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class SystemSurveyServicesController(ISender sender)
    : ControllerBase
{
    /// <summary>Lấy lịch sử giá bất biến của một service.</summary>
    [HttpGet("{serviceId:guid}/prices")]
    [ProducesResponseType<IReadOnlyList<SurveyServicePriceHistoryApiResponse>>(
        StatusCodes.Status200OK)]
    public async Task<IResult> GetPriceHistory(
        [FromRoute] Guid serviceId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetSurveyServicePriceHistoryQuery(serviceId),
            cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            prices => Results.Ok(prices.Select(price =>
                new SurveyServicePriceHistoryApiResponse(
                    price.PriceVersionId,
                    price.SurveyServiceId,
                    price.PricePerPole,
                    price.LegacyPricePerHa,
                    price.Currency,
                    price.EffectiveFrom,
                    price.EffectiveTo,
                    price.CreatedBy,
                    price.CreatedAt,
                    price.IsLegacyPerHectarePrice,
                    price.MappingPricePerPole,
                    price.PlantHealthPricePerPole))));
    }
}
