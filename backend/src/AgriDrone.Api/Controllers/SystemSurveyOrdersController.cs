using AgriDrone.Api.Contracts.Surveys.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers;

[ApiController]
[Route("api/system-admin/survey-orders")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class SystemSurveyOrdersController(
    IQualityRefundWorkflow qualityRefunds)
    : ControllerBase
{
    /// <summary>Admin xem danh sách báo sai kết quả, ưu tiên hồ sơ cần xử lý.</summary>
    [HttpGet("quality-refunds")]
    public async Task<IResult> GetQualityRefundQueue(
        [FromQuery] QualityRefundStatus? status,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await qualityRefunds.GetAdminQueueAsync(
            status, pageNumber, pageSize, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Admin xem hồ sơ báo sai kết quả và số tiền thực thu của đơn.</summary>
    [HttpGet("{orderId:guid}/quality-refunds")]
    public async Task<IResult> GetQualityRefunds(
        [FromRoute] Guid orderId,
        CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetAdminCasesAsync(orderId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Chỉ Admin kết luận báo lỗi và duyệt hoàn tiền (tự động tính tách phần MAP/Bệnh/Di chuyển theo §7B hoặc cho phép Admin nhập mức duyệt hợp lệ).</summary>
    [HttpPost("{orderId:guid}/quality-refunds/{caseId:guid}/decision")]
    public async Task<IResult> DecideQualityRefund(
        [FromRoute] Guid orderId,
        [FromRoute] Guid caseId,
        [FromBody] DecideQualityRefundRequest request,
        CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.DecideAsync(orderId, caseId,
            request.Approve, request.Reason, request.ExpectedVersion,
            request.ApprovedAmount, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Upload ảnh biên lai PNG/JPEG tối đa 5 MB vào kho riêng tư.</summary>
    [HttpPost("{orderId:guid}/quality-refunds/{caseId:guid}/transfer-evidence")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IResult> UploadTransferEvidence(Guid orderId, Guid caseId, IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is <= 0 or > 5 * 1024 * 1024)
            return Results.BadRequest(new { detail = "Chọn ảnh PNG/JPEG không quá 5 MB." });
        await using var content = file.OpenReadStream();
        var result = await qualityRefunds.UploadTransferEvidenceAsync(orderId, caseId, content, cancellationToken);
        return result.ToHttpResult(HttpContext, value => Results.Ok(new { transferEvidenceReference = value }));
    }

    /// <summary>Admin xem biên lai hoàn tiền qua URL tạm thời.</summary>
    [HttpGet("{orderId:guid}/quality-refunds/{caseId:guid}/transfer-evidence")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IResult> GetTransferEvidence(Guid orderId, Guid caseId, CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.GetTransferEvidenceAsync(orderId, caseId, false, cancellationToken);
        return result.ToHttpResult(HttpContext, value => Results.Ok(new { url = value.AbsoluteUri }));
    }

    /// <summary>Chỉ Admin ghi nhận khoản đã chuyển qua ứng dụng ngân hàng.</summary>
    [HttpPost("{orderId:guid}/quality-refunds/{caseId:guid}/record-transfer")]
    public async Task<IResult> RecordQualityRefundTransfer(
        [FromRoute] Guid orderId,
        [FromRoute] Guid caseId,
        [FromBody] RecordQualityRefundTransferRequest request,
        CancellationToken cancellationToken)
    {
        var result = await qualityRefunds.RecordTransferAsync(orderId, caseId,
            request.BankTransferReference, request.TransferEvidenceReference, request.ExpectedVersion, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Dọn dẹp các tài liệu ủy quyền khảo sát mồ côi trong MinIO bucket (dành cho SystemAdmin).</summary>
    [HttpPost("evidences/purge-orphaned")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IResult> PurgeOrphanedEvidences(
        [FromServices] AgriDrone.Integrations.Media.ISurveyAuthorizationStorageCleaner cleaner,
        CancellationToken cancellationToken)
    {
        var purgedCount = await cleaner.PurgeOrphanedEvidencesAsync(cancellationToken);
        return Results.Ok(new { PurgedCount = purgedCount });
    }

    /// <summary>Liệt kê các tài liệu ủy quyền khảo sát mồ côi trong MinIO bucket (dành cho SystemAdmin).</summary>
    [HttpGet("evidences/orphaned")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IResult> ListOrphanedEvidences(
        [FromServices] AgriDrone.Integrations.Media.ISurveyAuthorizationStorageCleaner cleaner,
        CancellationToken cancellationToken)
    {
        var items = await cleaner.ListOrphanedEvidencesAsync(cancellationToken);
        return Results.Ok(new { Count = items.Count, Items = items });
    }
}
