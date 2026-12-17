using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyOrderCancelledEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyOrderCancelled;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var reason = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.Reason);
        var retainedDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RetainedAmount));
        var refundDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RefundAmount));

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var occurredRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.OccurredAt);
        var occurredDisplay = occurredRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(occurredRaw);

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var timeHtml = occurredDisplay is null
            ? string.Empty
            : $"<div><strong>Thời điểm hủy:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>";

        var innerHtml = $"""
            {greetingHtml}
            <p>Đơn hàng khảo sát <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong> đã được chuyển sang trạng thái <strong>Đã hủy</strong>.</p>
            <div style="background-color:#fef2f2;border-left:4px solid #dc2626;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                {timeHtml}
                <div><strong>Lý do hủy đơn:</strong> {VietnameseEmailFormatting.EncodeHtml(reason)}</div>
                <div><strong>Chi phí giữ lại:</strong> {VietnameseEmailFormatting.EncodeHtml(retainedDisplay)}</div>
                <div><strong>Số tiền hoàn dự kiến:</strong> {VietnameseEmailFormatting.EncodeHtml(refundDisplay)}</div>
            </div>
            <p>Nếu đơn có khoản tiền được hoàn lại, quản trị viên sẽ xử lý chuyển khoản và gửi thông báo xác nhận ngay khi hoàn tất.</p>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";
        var timeText = occurredDisplay is null ? string.Empty : $"{Environment.NewLine}Thời điểm hủy: {occurredDisplay}";

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Thông báo hủy đơn hàng {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Thông báo hủy đơn hàng khảo sát",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"Đơn hàng {orderNumber} ({serviceName} - {farmName}) đã được hủy.{timeText}{Environment.NewLine}" +
                $"Lý do: {reason}{Environment.NewLine}" +
                $"Chi phí giữ lại: {retainedDisplay} | Số tiền hoàn dự kiến: {refundDisplay}",
            MessageId: messageId);
    }
}
