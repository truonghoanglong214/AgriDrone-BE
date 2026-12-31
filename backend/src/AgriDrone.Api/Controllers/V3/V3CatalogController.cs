using AgriDrone.Api.Contracts.Surveys.V3;
using AgriDrone.Api.Surveys;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Features.Catalogue.GetPublicCatalogueV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.SearchFarmAddressV3;
using AgriDrone.SharedInfrastructure.Http;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/catalog")]
[AllowAnonymous]
public sealed class V3CatalogController(ISender sender) : ControllerBase
{
    /// <summary>Lấy danh mục dịch vụ khảo sát V3 công khai (MAP, COMBO).</summary>
    /// <remarks>
    /// Trả về các dịch vụ V3 đang hiệu lực kèm biểu giá theo trụ và chính sách cọc chung.
    /// Trường isBookable phản ánh cổng đặt hàng công khai (mặc định false đến khi go-live).
    /// </remarks>
    [HttpGet("survey-services")]
    [ProducesResponseType<PublicCatalogueV3Response>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetCatalogue(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetPublicCatalogueV3Query(), cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            catalogue => catalogue is null
                ? Results.NotFound()
                : Results.Ok(catalogue));
    }

    /// <summary>Tạm tính khoảng cách ô tô (Geoapify), phí di chuyển, tiền cọc và tổng hóa đơn tham khảo.</summary>
    /// <remarks>
    /// Tiền cọc luôn được tính theo công thức thống nhất 100% Phí di chuyển + 30% Phí sàn gói (không phụ thuộc số trụ ước lượng).
    /// Khoảng cách được đo từ tọa độ trạm xuất phát qua Geoapify Route Matrix (tự động fallback đường chim bay × 1,3 khi mất mạng).
    /// </remarks>
    [HttpPost("pricing-estimate")]
    [EnableRateLimiting(V3PublicRateLimitPolicies.PricingEstimate)]
    [ProducesResponseType<PublicSurveyPricingEstimateApiResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IResult> EstimatePricing(
        [FromBody] EstimateSurveyPricingV3ApiRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new EstimateSurveyPricingV3Query(
                request.PackageKind,
                request.DestinationLatitude,
                request.DestinationLongitude,
                request.EstimatedPoleCount),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            estimate => Results.Ok(new PublicSurveyPricingEstimateApiResponse(
                estimate.PackageKind,
                estimate.DistanceKm,
                estimate.DistanceSource,
                estimate.EstimatedDriveDurationMinutes,
                estimate.IsServiceable,
                estimate.OutOfRangeMessage,
                estimate.PricePerPolePerService,
                estimate.MinimumTripFee,
                estimate.TravelFee,
                estimate.DepositServicePart,
                estimate.DepositAmount,
                estimate.EstimatedPoleCount,
                estimate.EstimatedServiceFee,
                estimate.EstimatedTotalInvoice,
                estimate.EstimatedRemainingBalance,
                estimate.Currency,
                estimate.TaxAndPaymentNote)));
    }

    /// <summary>Tìm kiếm gợi ý địa chỉ tại Việt Nam qua Geoapify Autocomplete để chọn nhanh vị trí vườn / trạm trên bản đồ.</summary>
    [HttpGet("geocode-search")]
    [EnableRateLimiting(V3PublicRateLimitPolicies.PricingEstimate)]
    [ProducesResponseType<IReadOnlyList<GeocodeSuggestion>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IResult> SearchAddress(
        [FromQuery] string? q,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        var result = await sender.Send(
            new SearchFarmAddressV3Query(q, limit),
            cancellationToken);

        return result.ToHttpResult(HttpContext, Results.Ok);
    }
}
