using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class QualityRefundTransferredEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.QualityRefundTransferred;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var caseId = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.CaseId);
        var refundDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RefundAmount));
        var transferRef = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.TransferReference);
        var occurredDisplay = VietnameseEmailFormatting.FormatTimestampOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OccurredAt));

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var farmName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.FarmName);
        var serviceName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.SurveyServiceName);

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var optionalHtml =
            (farmName is null ? string.Empty : $"<div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>") +
            (serviceName is null ? string.Empty : $"<div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>");

        var innerHtml = $"""
            {greetingHtml}
            <p>AgriDrone xác nhận đã hoàn tất chuyển khoản hoàn tiền cho hồ sơ khiếu nại chất lượng (mã <strong>{VietnameseEmailFormatting.EncodeHtml(caseId)}</strong>) của đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong>.</p>
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                {optionalHtml}
                <div><strong>Số tiền đã chuyển khoản:</strong> {VietnameseEmailFormatting.EncodeHtml(refundDisplay)}</div>
                <div><strong>Mã tham chiếu chuyển khoản:</strong> {VietnameseEmailFormatting.EncodeHtml(transferRef)}</div>
                <div><strong>Thời gian ghi nhận:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>
            </div>
            <div style="background-color:#fffbeb;border-left:4px solid #d97706;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <strong>Lưu ý:</strong> Theo chính sách hoàn tiền chất lượng của AgriDrone, quyền truy cập bản kết quả khảo sát cũ của đơn hàng này đã được thu hồi.
            </div>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Đã chuyển khoản hoàn tiền khiếu nại đơn {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Xác nhận chuyển khoản hoàn tiền khiếu nại",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"AgriDrone đã chuyển khoản hoàn tiền cho hồ sơ khiếu nại {caseId} (đơn hàng {orderNumber}).{Environment.NewLine}" +
                $"Số tiền: {refundDisplay}{Environment.NewLine}" +
                $"Mã tham chiếu chuyển khoản: {transferRef}{Environment.NewLine}" +
                $"Thời gian: {occurredDisplay}{Environment.NewLine}" +
                "Lưu ý: Theo chính sách hoàn tiền chất lượng, quyền truy cập bản kết quả khảo sát cũ của đơn hàng này đã được thu hồi.",
            MessageId: messageId);
    }
}
