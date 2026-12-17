using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyRequestRejectedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyRequestRejected;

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
        var rejectionReason = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.RejectionReason);

        var encodedApplicantName = VietnameseEmailFormatting.EncodeHtml(applicantName);
        var encodedRequestNumber = VietnameseEmailFormatting.EncodeHtml(requestNumber);
        var encodedServiceName = VietnameseEmailFormatting.EncodeHtml(serviceName);
        var encodedReason = VietnameseEmailFormatting.EncodeHtml(rejectionReason);
        var subjectRequestNumber = EmailTemplateVariables.ForSubject(
            requestNumber);

        var innerHtml = $"""
            <p>Xin chào <strong>{encodedApplicantName}</strong>,</p>
            <p>
                Rất tiếc, yêu cầu khảo sát <strong>{encodedRequestNumber}</strong>
                cho dịch vụ <strong>{encodedServiceName}</strong> chưa được phê duyệt.
            </p>
            <div style="background-color:#fef2f2;border-left:4px solid #dc2626;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div style="font-weight:600;color:#991b1b;margin-bottom:4px;">Lý do từ chối:</div>
                <div style="color:#7f1d1d;">{encodedReason}</div>
            </div>
            <p>Vui lòng điều chỉnh thông tin theo lý do trên và gửi lại yêu cầu mới trên hệ thống AgriDrone nếu cần hỗ trợ.</p>
            """;

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Yêu cầu khảo sát {subjectRequestNumber} không được phê duyệt",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Yêu cầu khảo sát không được phê duyệt",
                innerHtml),
            TextBody:
                $"Xin chào {applicantName},{Environment.NewLine}" +
                $"Rất tiếc, yêu cầu khảo sát {requestNumber} cho dịch vụ {serviceName} chưa được phê duyệt.{Environment.NewLine}" +
                $"Lý do từ chối: {rejectionReason}{Environment.NewLine}" +
                "Vui lòng kiểm tra lại thông tin và gửi yêu cầu mới trên hệ thống AgriDrone nếu cần.",
            MessageId: messageId);
    }
}
