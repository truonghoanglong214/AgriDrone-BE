using System.Globalization;
using System.Text;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class V3SurveyResultReleasedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.V3SurveyResultReleased;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var farmName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.FarmName);
        var serviceName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var claimDeadlineRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ClaimDeadlineAt);
        var claimDeadlineDisplay = claimDeadlineRaw is null
            ? null
            : VietnameseEmailFormatting.FormatTimestampOrRaw(claimDeadlineRaw);

        const string instruction = "Vui lòng đăng nhập hệ thống AgriDrone và mở chi tiết đơn để xem bản đồ/kết quả khảo sát và theo dõi thời hạn khiếu nại.";

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var detailsBuilder = new StringBuilder();
        if (farmName is not null)
        {
            detailsBuilder.Append(CultureInfo.InvariantCulture, $"<div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>");
        }
        if (serviceName is not null)
        {
            detailsBuilder.Append(CultureInfo.InvariantCulture, $"<div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>");
        }
        if (claimDeadlineDisplay is not null)
        {
            detailsBuilder.Append(CultureInfo.InvariantCulture, $"<div><strong>Hạn gửi khiếu nại chất lượng:</strong> {VietnameseEmailFormatting.EncodeHtml(claimDeadlineDisplay)}</div>");
        }

        var detailsBoxHtml = detailsBuilder.Length > 0
            ? $"""
               <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                   {detailsBuilder}
               </div>
               """
            : string.Empty;

        var innerHtml = $"""
            {greetingHtml}
            <p>Kết quả khảo sát của đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong> đã được phát hành trên hệ thống AgriDrone.</p>
            {detailsBoxHtml}
            <p>{instruction}</p>
            """;

        var textBuilder = new StringBuilder();
        textBuilder.AppendLine(applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},");
        textBuilder.AppendLine(CultureInfo.InvariantCulture, $"Kết quả đơn hàng {orderNumber} đã được phát hành.");
        if (farmName is not null)
        {
            textBuilder.AppendLine(CultureInfo.InvariantCulture, $"Trang trại: {farmName}");
        }
        if (serviceName is not null)
        {
            textBuilder.AppendLine(CultureInfo.InvariantCulture, $"Dịch vụ: {serviceName}");
        }
        if (claimDeadlineDisplay is not null)
        {
            textBuilder.AppendLine(CultureInfo.InvariantCulture, $"Hạn gửi khiếu nại chất lượng: {claimDeadlineDisplay}");
        }
        textBuilder.Append(instruction);

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Đã phát hành kết quả đơn khảo sát {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Kết quả khảo sát đã sẵn sàng",
                innerHtml),
            TextBody: textBuilder.ToString(),
            MessageId: messageId);
    }
}
