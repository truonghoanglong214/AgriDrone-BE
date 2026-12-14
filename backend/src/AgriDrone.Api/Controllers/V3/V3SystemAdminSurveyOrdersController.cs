using AgriDrone.Api.Contracts.Surveys.Payments;
using AgriDrone.Api.Contracts.Surveys.V3;
using AgriDrone.Api.Mapping;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetV3SystemAdminOrders;
using AgriDrone.Modules.Surveys.Application.Features.Payments.GetSystemAdminSurveyPaymentHistory;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Pagination;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/survey-orders")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class V3SystemAdminSurveyOrdersController(
    ISender sender,
    ISurveyCaptureExecutionCoordinator captureCoordinator,
    IExecutionContext executionContext,
    IV3OrderLifecycleActions lifecycleActions,
    IManagerFlightDeadlineOverrunCoordinator overrunCoordinator,
    ICaptureFieldCheckinCoordinator fieldCheckinCoordinator) : ControllerBase
{
    /// <summary>Lấy danh sách đơn khảo sát V3 toàn hệ thống (hỗ trợ lọc theo orderId, orderNumber, status, tenantId, farmId, serviceCode, và thời gian year/month/quarter theo múi giờ VN).</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<V3SystemAdminSurveyOrderItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IResult> GetOrders(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? orderId = null,
        [FromQuery] string? orderNumber = null,
        [FromQuery] SurveyOrderStatus? status = null,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] Guid? farmId = null,
        [FromQuery] string? serviceCode = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] int? quarter = null,
        CancellationToken cancellationToken = default)
    {
        var result = await sender.Send(
            new GetV3SystemAdminOrdersQuery(
                pageNumber,
                pageSize,
                orderId,
                orderNumber,
                status,
                tenantId,
                farmId,
                serviceCode,
                year,
                month,
                quarter),
            cancellationToken);
        return result.ToHttpResult(HttpContext, page => Results.Ok(page));
    }

    /// <summary>Lấy chi tiết một đơn khảo sát V3 dành cho System Admin.</summary>
    [HttpGet("{orderId:guid}")]
    [ProducesResponseType<V3SystemAdminSurveyOrderDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetOrder(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetV3SystemAdminOrderQuery(orderId), cancellationToken);
        return result.ToHttpResult(HttpContext, order => Results.Ok(order));
    }

    /// <summary>System Admin xem lịch sử thanh toán của đơn khảo sát V3.</summary>
    [HttpGet("{orderId:guid}/payments")]
    [ProducesResponseType<SurveyPaymentHistoryApiResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetPaymentHistory(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetSystemAdminSurveyPaymentHistoryQuery(orderId, ContractScope.V3),
            cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(SurveyPaymentResponseMapper.ToResponse(response)));
    }

    /// <summary>System Admin xem hóa đơn chốt hiện hành của đơn khảo sát V3.</summary>
    [HttpGet("{orderId:guid}/invoice")]
    [ProducesResponseType<V3TenantOwnerInvoiceApiResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetInvoice(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetV3SystemAdminOrderInvoiceQuery(orderId), cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(V3SurveyResultAndInvoiceMapper.ToResponse(response)));
    }
    [HttpGet("{orderId:guid}/cancellation-request")]
    [ProducesResponseType<V3CancellationRequestView>(StatusCodes.Status200OK)]
    public async Task<IResult> GetCancellationRequest(Guid orderId, CancellationToken cancellationToken)
    {
        var result = await lifecycleActions.GetCancellationRequestAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, response => Results.Ok(response));
    }

    [HttpPut("{orderId:guid}/manager")]
    [ProducesResponseType<V3OrderManagerChangeView>(StatusCodes.Status200OK)]
    public async Task<IResult> AssignManager(
        Guid orderId, [FromBody] AssignV3OrderManagerRequest request, CancellationToken cancellationToken)
    {
        var result = await lifecycleActions.AssignManagerAsync(orderId, request.ExpectedOrderVersion!.Value,
            request.OperationId, request.ManagerProfileId, request.Reason, request.FlightDeadlineDays, cancellationToken);
        return result.ToHttpResult(HttpContext, response => Results.Ok(response));
    }

    [HttpGet("{orderId:guid}/cancellation-refunds")]
    [ProducesResponseType<IReadOnlyList<V3CancellationRefundView>>(StatusCodes.Status200OK)]
    public async Task<IResult> GetCancellationRefunds(Guid orderId, CancellationToken cancellationToken)
    {
        var result = await lifecycleActions.GetCancellationRefundsAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, response => Results.Ok(response));
    }

    [HttpPost("{orderId:guid}/cancellation-refunds/{obligationId:guid}/record-transfer")]
    [ProducesResponseType<V3CancellationRefundTransferView>(StatusCodes.Status200OK)]
    public async Task<IResult> RecordCancellationRefundTransfer(
        Guid orderId, Guid obligationId, [FromBody] RecordV3CancellationRefundTransferRequest request,
        CancellationToken cancellationToken)
    {
        var result = await lifecycleActions.RecordCancellationRefundTransferAsync(orderId, obligationId,
            request.OperationId, request.TransferReference, request.Amount, cancellationToken);
        return result.ToHttpResult(HttpContext, response => Results.Ok(response));
    }

    [HttpPost("{orderId:guid}/cancellation-decisions")]
    public async Task<IResult> DecideCancellation(
        [FromRoute] Guid orderId,
        [FromBody] DecideV3OrderCancellationRequest request,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized ||
            executionContext.ActorId is not Guid actorId ||
            actorId == Guid.Empty ||
            executionContext.CorrelationId == Guid.Empty)
        {
            return Results.Forbid();
        }

        if (request.DecisionKind == CaptureCancellationDecisionKind.CustomerBeforeCapture)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.DecisionKind)] =
                    ["CustomerBeforeCapture must use the Tenant Owner cancellation route."]
            });
        }

        var result = await captureCoordinator.CancelOrderAsync(
            new CancelCaptureOrderRequest(
                orderId,
                request.ExpectedOrderVersion!.Value,
                actorId,
                request.RequesterId!.Value,
                request.DecisionKind!.Value,
                request.RequestedRetentionAmount,
                request.InputApprovalEvidenceId,
                request.ReasonCode,
                request.ReasonDescription,
                executionContext.CorrelationId,
                request.OperationId!.Value,
                request.PayloadFingerprint),
            cancellationToken);
        return result.Success
            ? Results.Ok(result)
            : Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.ErrorCode ?? "V3 cancellation conflict",
                detail: result.ErrorMessage);
    }

    /// <summary>Đối soát và xử lý hold tài chính (KeepExcluded / AllocateToCurrentInvoice / RouteToRefund) cho đơn V3.</summary>
    [HttpPost("{orderId:guid}/funding-reconciliations")]
    [ProducesResponseType<V3FundingReconciliationApiResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IResult> ReconcileFunding(
        [FromRoute] Guid orderId,
        [FromBody] ReconcileV3SurveyOrderFundingRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            V3SurveyResultAndInvoiceMapper.ToCommand(orderId, request),
            cancellationToken);
        return result.ToHttpResult(
            HttpContext,
            response => Results.Ok(V3SurveyResultAndInvoiceMapper.ToResponse(response)));
    }

    /// <summary>Admin xem danh sách giải trình quá hạn / xin gia hạn hạn bay của đơn khảo sát V3.</summary>
    [HttpGet("{orderId:guid}/deadline-overruns")]
    [ProducesResponseType<IReadOnlyList<ManagerDeadlineOverrunView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetDeadlineOverruns(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await overrunCoordinator.GetOrderOverrunsAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Admin duyệt hoặc từ chối yêu cầu gia hạn hạn bay / giải trình quá hạn.</summary>
    [HttpPost("{orderId:guid}/deadline-overruns/{overrunId:guid}/decide")]
    [ProducesResponseType<ManagerDeadlineOverrunView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IResult> DecideDeadlineOverrun(
        [FromRoute] Guid orderId,
        [FromRoute] Guid overrunId,
        [FromBody] DecideManagerDeadlineOverrunRequest request,
        CancellationToken cancellationToken)
    {
        var result = await overrunCoordinator.DecideOverrunAsync(
            orderId,
            overrunId,
            request.Approved,
            request.ReviewNote,
            request.ApprovedExtensionDays,
            cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Admin lấy pre-signed URL tạm thời xem tệp minh chứng quá hạn từ MinIO.</summary>
    [HttpGet("{orderId:guid}/deadline-overruns/{overrunId:guid}/evidence-url")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetDeadlineOverrunEvidenceUrl(
        [FromRoute] Guid orderId,
        [FromRoute] Guid overrunId,
        CancellationToken cancellationToken)
    {
        var result = await overrunCoordinator.GetEvidenceDownloadUriAsync(orderId, overrunId, cancellationToken);
        return result.ToHttpResult(HttpContext, uri => Results.Ok(new { url = uri.AbsoluteUri }));
    }

    /// <summary>Admin xem danh sách bằng chứng check-in hiện trường của đơn khảo sát V3.</summary>
    [HttpGet("{orderId:guid}/field-evidences")]
    [ProducesResponseType<IReadOnlyList<CaptureFieldEvidenceView>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetFieldEvidences(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await fieldCheckinCoordinator.GetOrderEvidencesAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Admin lấy pre-signed URL tạm thời xem ảnh check-in hiện trường từ MinIO.</summary>
    [HttpGet("{orderId:guid}/field-evidences/{evidenceId:guid}/url")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetFieldEvidenceUrl(
        [FromRoute] Guid orderId,
        [FromRoute] Guid evidenceId,
        CancellationToken cancellationToken)
    {
        var result = await fieldCheckinCoordinator.GetEvidenceDownloadUriAsync(
            orderId,
            attemptId: null,
            evidenceId,
            cancellationToken);
        return result.ToHttpResult(HttpContext, uri => Results.Ok(new { url = uri.AbsoluteUri }));
    }
}
