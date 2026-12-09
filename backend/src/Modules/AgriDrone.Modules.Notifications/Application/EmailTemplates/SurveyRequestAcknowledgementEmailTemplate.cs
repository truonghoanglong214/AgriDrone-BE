using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyRequestAcknowledgementEmailTemplate
    : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyRequestAcknowledgement;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var applicantName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.ApplicantName);
        var requestNumber = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.RequestNumber);
        var serviceName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.SurveyServiceName);

        var encodedApplicantName = VietnameseEmailFormatting.EncodeHtml(applicantName);
        var encodedRequestNumber = VietnameseEmailFormatting.EncodeHtml(requestNumber);
        var encodedServiceName = VietnameseEmailFormatting.EncodeHtml(serviceName);
        var subjectRequestNumber = EmailTemplateVariables.ForSubject(
            requestNumber);

        var innerHtml = $"""
            <p>Xin chào <strong>{encodedApplicantName}</strong>,</p>
            <p>
                Hệ thống <strong>AgriDrone</strong> đã tiếp nhận yêu cầu khảo sát
                <strong>{encodedRequestNumber}</strong> cho dịch vụ
                <strong>{encodedServiceName}</strong>.
            </p>
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Trạng thái hiện tại:</strong> Đã tiếp nhận (Chờ kiểm tra)</div>
                <div>Đội ngũ quản trị viên sẽ xem xét hồ sơ và phản hồi qua email trong thời gian sớm nhất.</div>
            </div>
            """;

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Đã tiếp nhận yêu cầu khảo sát {subjectRequestNumber}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Đã tiếp nhận yêu cầu khảo sát",
                innerHtml),
            TextBody:
                $"Xin chào {applicantName},{Environment.NewLine}" +
                $"Hệ thống AgriDrone đã tiếp nhận yêu cầu khảo sát {requestNumber} cho dịch vụ {serviceName}.{Environment.NewLine}" +
                "Trạng thái hiện tại: Đã tiếp nhận (Chờ kiểm tra). Đội ngũ quản trị viên sẽ xem xét và phản hồi qua email trong thời gian sớm nhất.",
            MessageId: messageId);
    }
}
