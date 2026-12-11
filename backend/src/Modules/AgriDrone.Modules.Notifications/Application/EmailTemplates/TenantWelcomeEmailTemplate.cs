using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class TenantWelcomeEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.TenantWelcome;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var userName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.UserName);
        var tenantName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.TenantName);
        var roleName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.RoleName);

        var encodedUserName = VietnameseEmailFormatting.EncodeHtml(userName);
        var encodedTenantName = VietnameseEmailFormatting.EncodeHtml(tenantName);
        var encodedRoleName = VietnameseEmailFormatting.EncodeHtml(roleName);
        var subjectTenantName = EmailTemplateVariables.ForSubject(tenantName);

        var innerHtml = $"""
            <p>Xin chào <strong>{encodedUserName}</strong>,</p>
            <p>
                Tài khoản của bạn tại doanh nghiệp <strong>{encodedTenantName}</strong>
                đã được kích hoạt thành công với vai trò <strong>{encodedRoleName}</strong>.
            </p>
            <p>Bạn đã có thể đăng nhập vào hệ thống AgriDrone để theo dõi đơn khảo sát, xác nhận lịch bay và quản lý trang trại của mình.</p>
            """;

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Chào mừng bạn đến với {subjectTenantName}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Chào mừng bạn đến với AgriDrone",
                innerHtml),
            TextBody:
                $"Xin chào {userName},{Environment.NewLine}" +
                $"Tài khoản của bạn tại doanh nghiệp {tenantName} đã được kích hoạt thành công với vai trò {roleName}.{Environment.NewLine}" +
                "Bạn đã có thể đăng nhập vào hệ thống AgriDrone để theo dõi đơn khảo sát và quản lý trang trại.",
            MessageId: messageId);
    }
}
