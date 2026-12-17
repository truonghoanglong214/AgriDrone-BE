using AgriDrone.Api.Contracts.Surveys.Orders;
using AgriDrone.Api.Contracts.Surveys.Payments;
using AgriDrone.Api.Mapping;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Application.Features.BoundaryCapture;
using AgriDrone.Modules.Surveys.Application.Features.BoundaryCapture.GetBoundaryCaptureSession;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetAssignedSurveyOrders;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetSurveyOrderBoundaryScope;
using AgriDrone.Modules.Surveys.Application.Features.Orders.MarkFarmBoundaryOnOrthophoto;
using AgriDrone.Modules.Surveys.Application.Features.Orders.VerifySurveyOrderBoundaryAndScope;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using AgriDrone.SharedKernel.Application.Pagination;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers;

[ApiController]
[Route("api/system-manager/survey-orders")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemManager)]
public sealed class SystemManagerSurveyOrdersController(
    ISender sender,
    IQualityRefundWorkflow qualityRefunds)
    : ControllerBase
{
    /// <summary>Manager đang phụ trách Farm xem các báo cáo sai kết quả.</summary>
    [HttpGet("{orderId:guid}/quality-refunds")]
    public async Task<IResult> GetQualityRefunds(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetManagerCasesAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Manager xác minh từng trụ; chỉ Admin được quyết định hoàn tiền.</summary>
    [HttpPost("{orderId:guid}/quality-refunds/{caseId:guid}/verify")]
    public async Task<IResult> VerifyQualityRefund(
        [FromRoute] Guid orderId,
        [FromRoute] Guid caseId,
        [FromBody] VerifyQualityRefundRequest request,
        CancellationToken cancellationToken)
    {
        var findings = request.Findings?.Select(item => item is null
            ? null!
            : new VerifiedPoleIssue(item.PoleCode, item.ConfirmedError, item.Reason))
            .ToArray() ?? [];
        var result = await qualityRefunds.VerifyByManagerAsync(
            orderId, caseId, findings, request.Reason,
            request.ExpectedVersion, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Lấy danh sách SurveyOrder thuộc các farm đang được phân công.</summary>
    /// <remarks>
    /// Backend tự xác định SystemManager từ access token. Có thể lọc theo status;
    /// kết quả chứa SurveyOrderId và Version để tiếp tục các bước boundary-scope.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<PagedResult<AssignedSurveyOrderApiResponse>>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IResult> GetAssignedOrders(
        [FromQuery] GetAssignedSurveyOrdersRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetAssignedSurveyOrdersQuery(
                SurveyOrderResponseMapper.MapFilterStatus(request.Status),
                request.PageNumber,
                request.PageSize),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            page => Results.Ok(SurveyOrderResponseMapper.ToResponse(page)));
    }

    /// <summary>
    /// Lấy Order, approved FarmBoundary và Zone scope để SystemManager review.
    /// </summary>
    [HttpGet("{orderId:guid}/boundary-scope")]
    [ProducesResponseType<GetSurveyOrderBoundaryScopeApiResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetBoundaryScope(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetSurveyOrderBoundaryScopeQuery(orderId),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(
                SurveyOrderResponseMapper.ToResponse(response)));
    }

    /// <summary>
    /// Xác minh FarmBoundary và scope của SurveyOrder được phân công.
    /// </summary>
    /// <remarks>
    /// Geometry là GeoJSON Polygon WGS84 (SRID 4326). Backend re-check primary
    /// manager assignment, Zone containment, current base map và confirmed pole
    /// inventory trong cùng transaction; client không quyết định baseline state.
    /// </remarks>
    [HttpPost("{orderId:guid}/boundary-scope/verify")]
    [ProducesResponseType<VerifySurveyOrderBoundaryAndScopeApiResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IResult> VerifyBoundaryAndScope(
        [FromRoute] Guid orderId,
        [FromBody] VerifySurveyOrderBoundaryAndScopeRequest request,
        CancellationToken cancellationToken)
    {
        var boundary = GeoJsonGeometryMapper.ToPolygon(request.Boundary)!;
        var result = await sender.Send(
            new VerifySurveyOrderBoundaryAndScopeCommand(
                orderId,
                boundary,
                request.Reason,
                request.EvidenceReference,
                request.ExpectedOrderVersion!.Value,
                request.ExpectedCurrentBoundaryVersionNumber,
                ParseScopeType(request.ScopeType),
                request.ZoneIds ?? []),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(
                SurveyOrderResponseMapper.ToResponse(response)));
    }

    /// <summary>Lấy thông tin chi tiết và các samples đã đồng bộ của phiên capture.</summary>
    [HttpGet("{orderId:guid}/boundary-capture-sessions/{sessionId:guid}")]
    [ProducesResponseType<BoundaryCaptureApiResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetBoundaryCaptureSession(
        [FromRoute] Guid orderId,
        [FromRoute] Guid sessionId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetBoundaryCaptureSessionQuery(
                orderId,
                sessionId),
            cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(MapBoundaryCapture(response)));
    }

    /// <summary>
    /// Chấm 4 góc ranh giới trên ảnh trực giao Orthophoto sau chuyến bay Baseline Mapping.
    /// </summary>
    [HttpPost("{orderId:guid}/farm-boundary/mark-orthophoto-corners")]
    [ProducesResponseType<MarkFarmBoundaryOnOrthophotoResponse>(
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IResult> MarkOrthophotoCorners(
        [FromRoute] Guid orderId,
        [FromBody] MarkOrthophotoCornersRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new MarkFarmBoundaryOnOrthophotoCommand(
                orderId,
                request.Corners,
                request.ExpectedOrderVersion,
                request.Reason,
                request.EvidenceReference),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(response));
    }

    private static SurveyScopeType ParseScopeType(string scopeType) =>
        scopeType.Trim().ToUpperInvariant() switch
        {
            "FARM_WIDE" => SurveyScopeType.FarmWide,
            "ZONES" => SurveyScopeType.Zones,
            _ => throw new ArgumentException(
                "ScopeType must be FARM_WIDE or ZONES.", nameof(scopeType))
        };

    private static BoundaryCaptureApiResponse MapBoundaryCapture(
        BoundaryCaptureResponse response) => new(
            response.SurveyOrderId,
            response.SessionId,
            response.StartOperationId,
            response.FarmId,
            response.AppointmentId,
            response.AppointmentVersion,
            response.SystemManagerProfileId,
            response.DroneId,
            response.Status.ToString(),
            response.FarmBoundaryVersionId,
            response.BaselineRoutePlanId,
            response.OrderStatus.ToString(),
            response.OrderVersion,
            response.SessionVersion,
            response.Samples.Select(item => new BoundaryCaptureSampleApiResponse(
                item.Id,
                item.ClientOperationId,
                item.SequenceNumber,
                item.Latitude,
                item.Longitude,
                item.HorizontalAccuracyMeters,
                item.CapturedAt,
                item.ReceivedAt)).ToArray());
}
