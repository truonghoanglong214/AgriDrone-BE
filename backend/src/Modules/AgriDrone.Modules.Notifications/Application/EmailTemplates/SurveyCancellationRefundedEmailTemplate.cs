using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyCancellationRefundedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyCancellationRefunded;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var refundDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RefundAmount));
        var transferRef = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.TransferReference);
        var occurredDisplay = VietnameseEmailFormatting.FormatTimestampOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OccurredAt));

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var innerHtml = $"""
            {greetingHtml}
            <p>AgriDrone xác nhận đã <strong>hoàn tiền hủy đơn</strong> cho đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong>.</p>
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                <div><strong>Số tiền đã hoàn:</strong> {VietnameseEmailFormatting.EncodeHtml(refundDisplay)}</div>
                <div><strong>Mã tham chiếu chuyển khoản:</strong> {VietnameseEmailFormatting.EncodeHtml(transferRef)}</div>
                <div><strong>Thời gian ghi nhận:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>
            </div>
            <p>Vui lòng kiểm tra tài khoản ngân hàng nhận tiền của bạn. Nếu cần hỗ trợ thêm, hãy liên hệ đội ngũ AgriDrone.</p>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Đã hoàn tiền hủy đơn {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Xác nhận hoàn tiền hủy đơn",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"AgriDrone đã hoàn tiền hủy đơn cho đơn hàng {orderNumber} ({serviceName} - {farmName}).{Environment.NewLine}" +
                $"Số tiền đã hoàn: {refundDisplay}{Environment.NewLine}" +
                $"Mã tham chiếu chuyển khoản: {transferRef}{Environment.NewLine}" +
                $"Thời gian ghi nhận: {occurredDisplay}",
            MessageId: messageId);
    }
}
