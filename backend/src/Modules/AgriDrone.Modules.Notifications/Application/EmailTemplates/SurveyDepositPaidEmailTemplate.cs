using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyDepositPaidEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyDepositPaid;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var paidDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.PaidAmount));
        var statusLabel = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.StatusLabel);

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var occurredRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.OccurredAt);
        var transferRef = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.TransferReference);
        var occurredDisplay = occurredRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(occurredRaw);

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var extraHtml =
            (transferRef is null ? string.Empty : $"<div><strong>Mã tham chiếu giao dịch:</strong> {VietnameseEmailFormatting.EncodeHtml(transferRef)}</div>") +
            (occurredDisplay is null ? string.Empty : $"<div><strong>Thời gian ghi nhận:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>");

        var innerHtml = $"""
            {greetingHtml}
            <p>Hệ thống AgriDrone xác nhận đã ghi nhận đầy đủ khoản <strong>tiền đặt cọc</strong> cho đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong>.</p>
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                <div><strong>Số tiền đã ghi nhận:</strong> {VietnameseEmailFormatting.EncodeHtml(paidDisplay)}</div>
                <div><strong>Trạng thái đơn hiện tại:</strong> {VietnameseEmailFormatting.EncodeHtml(statusLabel)}</div>
                {extraHtml}
            </div>
            <p>Cảm ơn bạn đã sử dụng dịch vụ của AgriDrone.</p>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";
        var extraText =
            (transferRef is null ? string.Empty : $"{Environment.NewLine}Mã tham chiếu giao dịch: {transferRef}") +
            (occurredDisplay is null ? string.Empty : $"{Environment.NewLine}Thời gian ghi nhận: {occurredDisplay}");

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Xác nhận đã nhận tiền đặt cọc đơn {EmailTemplateVariables.ForSubject(orderNumber)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Biên nhận ghi nhận tiền đặt cọc",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"Hệ thống AgriDrone đã ghi nhận đầy đủ khoản đặt cọc cho đơn hàng {orderNumber} ({serviceName} - {farmName}).{Environment.NewLine}" +
                $"Số tiền đã ghi nhận: {paidDisplay}{Environment.NewLine}" +
                $"Trạng thái đơn hiện tại: {statusLabel}{extraText}",
            MessageId: messageId);
    }
}
