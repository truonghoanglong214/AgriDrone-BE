using AgriDrone.Api.Contracts.Surveys.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers;

[ApiController]
[Route("api/tenant-owner/survey-orders")]
[Authorize(Policy = AccessAuthorizationPolicies.TenantOwner)]
public sealed class TenantOwnerSurveyOrdersController(
    IQualityRefundWorkflow qualityRefunds)
    : ControllerBase
{
    /// <summary>Owner gửi khiếu nại theo từng trụ trong kết quả đã phát hành.</summary>
    /// <remarks>Đơn V3 yêu cầu publicationId hiện hành từ claim-window. Hồ sơ hợp lệ gửi từ đúng deadlineExclusive bị từ chối với QualityRefund.ClaimWindowClosed.</remarks>
    [HttpPost("{orderId:guid}/quality-refunds")]
    [ProducesResponseType<QualityRefundCaseView>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IResult> ReportQualityRefund(
        [FromRoute] Guid orderId,
        [FromBody] ReportQualityRefundRequest request,
        CancellationToken cancellationToken)
    {
        var issues = request.Issues?.Select(item => item is null
            ? null!
            : new ReportedPoleIssue(item.PoleCode, item.IssueType, item.Details)).ToArray() ?? [];
        var result = await qualityRefunds.ReportAsync(orderId, issues,
            request.Description, request.EvidenceReference,
            request.RecipientBankName, request.RecipientAccountNumber,
            request.RecipientAccountName, cancellationToken, request.PublicationId);
        return result.ToHttpResult(HttpContext,
            response => Results.Json(response, statusCode: StatusCodes.Status201Created));
    }

    /// <summary>Owner xem quyền gửi khiếu nại và mốc hết hạn của kết quả đã phát hành.</summary>
    /// <remarks>
    /// V3 dùng hạn đã lưu theo ClaimPolicy chốt trên đơn. Legacy dùng 7 ngày lịch tại Asia/Ho_Chi_Minh, bỏ qua ngày thông báo.
    /// Client dùng canReport để mở form và hiển thị deadlineExclusive là mốc hết hạn.
    /// </remarks>
    [HttpGet("{orderId:guid}/quality-refunds/claim-window")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType<QualityRefundClaimWindowView>(StatusCodes.Status200OK)]
    public async Task<IResult> GetClaimWindow(Guid orderId, CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetOwnerClaimWindowAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Owner xem các báo cáo sai kết quả và trạng thái hoàn tiền của đơn.</summary>
    [HttpGet("{orderId:guid}/quality-refunds")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IResult> GetQualityRefunds(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetOwnerCasesAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Owner xem biên lai của đơn thuộc tenant hiện tại qua URL tạm thời.</summary>
    [HttpGet("{orderId:guid}/quality-refunds/{caseId:guid}/transfer-evidence")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IResult> GetTransferEvidence(Guid orderId, Guid caseId, CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetTransferEvidenceAsync(orderId, caseId, true, cancellationToken);
        return result.ToHttpResult(HttpContext, value => Results.Ok(new { url = value.AbsoluteUri }));
    }
}
