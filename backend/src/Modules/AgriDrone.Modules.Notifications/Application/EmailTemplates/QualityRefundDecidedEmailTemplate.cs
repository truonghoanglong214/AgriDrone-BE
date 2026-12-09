using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class QualityRefundDecidedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.QualityRefundDecided;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var caseId = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.CaseId);
        var decisionStatus = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.DecisionStatus);
        var refundDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RefundAmount));
        var reason = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.Reason);

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var farmName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.FarmName);
        var serviceName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var occurredRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.OccurredAt);
        var occurredDisplay = occurredRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(occurredRaw);

        var isApproved = string.Equals(decisionStatus, "APPROVED", StringComparison.OrdinalIgnoreCase);

        var subject = isApproved
            ? $"[AgriDrone] Yêu cầu hoàn tiền khiếu nại đơn {EmailTemplateVariables.ForSubject(orderNumber)} đã được duyệt"
            : $"[AgriDrone] Yêu cầu hoàn tiền khiếu nại đơn {EmailTemplateVariables.ForSubject(orderNumber)} không được chấp thuận";

        var heading = isApproved
            ? "Phê duyệt yêu cầu hoàn tiền khiếu nại"
            : "Từ chối yêu cầu hoàn tiền khiếu nại";

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var optionalHtml =
            (farmName is null ? string.Empty : $"<div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>") +
            (serviceName is null ? string.Empty : $"<div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>") +
            (occurredDisplay is null ? string.Empty : $"<div><strong>Thời gian quyết định:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>");

        var boxColor = isApproved ? "#f0fdf4" : "#fef2f2";
        var borderColor = isApproved ? "#16a34a" : "#dc2626";
        var resultLabel = isApproved ? "Đã phê duyệt hoàn tiền" : "Không được chấp thuận";
        var amountHtml = isApproved
            ? $"<div><strong>Số tiền được duyệt hoàn:</strong> {VietnameseEmailFormatting.EncodeHtml(refundDisplay)}</div>"
            : string.Empty;

        var closingHtml = isApproved
            ? "<p>Quản trị viên sẽ thực hiện chuyển khoản khoản tiền hoàn theo thông tin ngân hàng bạn đã cung cấp và thông báo khi hoàn tất.</p>"
            : "<p>Vui lòng đăng nhập vào hệ thống AgriDrone và mở hồ sơ khiếu nại để xem chi tiết kết quả xác minh.</p>";

        var innerHtml = $"""
            {greetingHtml}
            <p>Hồ sơ khiếu nại chất lượng (mã <strong>{VietnameseEmailFormatting.EncodeHtml(caseId)}</strong>) của đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong> đã có kết quả xử lý.</p>
            <div style="background-color:{boxColor};border-left:4px solid {borderColor};padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                {optionalHtml}
                <div><strong>Kết quả:</strong> {resultLabel}</div>
                {amountHtml}
                <div><strong>Nội dung quyết định / Ghi chú:</strong> {VietnameseEmailFormatting.EncodeHtml(reason)}</div>
            </div>
            {closingHtml}
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";
        var amountText = isApproved ? $"{Environment.NewLine}Số tiền được duyệt hoàn: {refundDisplay}" : string.Empty;

        return new EmailMessage(
            To: recipients,
            Subject: subject,
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(heading, innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"Hồ sơ khiếu nại {caseId} của đơn hàng {orderNumber} đã có kết quả: {resultLabel}.{amountText}{Environment.NewLine}" +
                $"Ghi chú quyết định: {reason}",
            MessageId: messageId);
    }
}
