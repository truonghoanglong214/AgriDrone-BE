using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyAppointmentProposedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyAppointmentProposed;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var startDisplay = VietnameseEmailFormatting.FormatTimestampOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.AppointmentStartAt));
        var endDisplay = VietnameseEmailFormatting.FormatTimestampOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.AppointmentEndAt));
        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var reason = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.Reason);
        var isFreeReflight = string.Equals(
            EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.IsFreeReflight),
            "true",
            StringComparison.OrdinalIgnoreCase);

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var reflightBannerHtml = isFreeReflight
            ? """
              <div style="background-color:#eff6ff;border-left:4px solid #2563eb;padding:10px 14px;margin:12px 0;border-radius:4px;">
                  <strong>Lịch bay lại miễn phí:</strong> Đây là lịch bay bổ sung nhằm đảm bảo chất lượng khảo sát từ AgriDrone.
              </div>
              """
            : string.Empty;

        var noteLineHtml = reason is null
            ? string.Empty
            : $"<div><strong>Ghi chú:</strong> {VietnameseEmailFormatting.EncodeHtml(reason)}</div>";

        var innerHtml = $"""
            {greetingHtml}
            <p>Đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong> vừa có một <strong>lịch bay đề xuất mới</strong>.</p>
            {reflightBannerHtml}
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                <div><strong>Thời gian bắt đầu:</strong> {VietnameseEmailFormatting.EncodeHtml(startDisplay)}</div>
                <div><strong>Thời gian kết thúc:</strong> {VietnameseEmailFormatting.EncodeHtml(endDisplay)}</div>
                {noteLineHtml}
            </div>
            <p>Vui lòng đăng nhập vào hệ thống AgriDrone để xem chi tiết và xác nhận lịch bay phù hợp.</p>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";
        var reflightText = isFreeReflight ? $"{Environment.NewLine}Lưu ý: Đây là lịch bay lại miễn phí đảm bảo chất lượng từ AgriDrone." : string.Empty;
        var reasonText = reason is null ? string.Empty : $"{Environment.NewLine}Ghi chú: {reason}";

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Đề xuất lịch bay mới cho đơn {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Đề xuất lịch bay khảo sát mới",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"Đơn hàng {orderNumber} ({serviceName} - {farmName}) vừa có lịch bay đề xuất mới.{reflightText}{Environment.NewLine}" +
                $"Bắt đầu: {startDisplay}{Environment.NewLine}" +
                $"Kết thúc: {endDisplay}{reasonText}{Environment.NewLine}" +
                "Vui lòng đăng nhập vào hệ thống AgriDrone để xác nhận lịch bay.",
            MessageId: messageId);
    }
}
