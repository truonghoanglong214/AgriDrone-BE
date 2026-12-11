using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class TenantInvitationEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.TenantInvitation;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var tenantName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.TenantName);
        var roleName = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.RoleName);
        var actionUrl = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.ActionUrl);
        var expiresAtRaw = EmailTemplateVariables.Require(
            variables,
            EmailTemplateVariableKeys.ExpiresAt);
        var expiresAtDisplay = VietnameseEmailFormatting.FormatTimestampOrRaw(expiresAtRaw);

        var encodedTenantName = VietnameseEmailFormatting.EncodeHtml(tenantName);
        var encodedRoleName = VietnameseEmailFormatting.EncodeHtml(roleName);
        var encodedActionUrl = VietnameseEmailFormatting.EncodeHtml(actionUrl);
        var encodedExpiresAt = VietnameseEmailFormatting.EncodeHtml(expiresAtDisplay);
        var subjectTenantName = EmailTemplateVariables.ForSubject(tenantName);
        var subjectRoleName = EmailTemplateVariables.ForSubject(roleName);

        var innerHtml = $"""
            <p>
                Bạn đã được mời tham gia doanh nghiệp <strong>{encodedTenantName}</strong>
                trên hệ thống <strong>AgriDrone</strong> với vai trò <strong>{encodedRoleName}</strong>.
            </p>
            <p style="margin:20px 0;">
                <a href="{encodedActionUrl}" style="display:inline-block;background-color:#15803d;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:6px;font-weight:600;">
                    Kích hoạt tài khoản
                </a>
            </p>
            <p>Liên kết kích hoạt này có hiệu lực đến <strong>{encodedExpiresAt}</strong>.</p>
            """;

        return new EmailMessage(
            To: recipients,
            Subject:
                $"[AgriDrone] Lời mời tham gia {subjectTenantName} với vai trò {subjectRoleName}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Lời mời kích hoạt tài khoản doanh nghiệp",
                innerHtml),
            TextBody:
                $"Bạn đã được mời tham gia {tenantName} với vai trò {roleName}.{Environment.NewLine}" +
                $"Kích hoạt tài khoản tại: {actionUrl}{Environment.NewLine}" +
                $"Hạn hiệu lực: {expiresAtDisplay}",
            MessageId: messageId);
    }
}
