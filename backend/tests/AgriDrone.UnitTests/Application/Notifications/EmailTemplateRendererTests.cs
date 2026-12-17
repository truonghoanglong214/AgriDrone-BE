using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Notifications.Application.EmailTemplates;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using Xunit;

namespace AgriDrone.UnitTests.Application.Notifications;

public sealed class EmailTemplateRendererTests
{
    [Fact]
    public void InvitationTemplateRendersAndHtmlEncodesVariables()
    {
        var renderer = new EmailTemplateRenderer(
            [new TenantInvitationEmailTemplate()]);

        var message = renderer.Render(
            EmailTemplateKeys.TenantInvitation,
            [new EmailRecipient("owner@example.com")],
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.TenantName] = "Farm <One>",
                [EmailTemplateVariableKeys.RoleName] = "Chủ doanh nghiệp",
                [EmailTemplateVariableKeys.ActionUrl] =
                    "https://example.test/accept?token=a&next=b",
                [EmailTemplateVariableKeys.ExpiresAt] =
                    "2026-09-12T00:00:00.0000000+00:00"
            },
            "notification@example.test");

        Assert.Contains("Farm &lt;One&gt;", message.HtmlBody);
        Assert.Contains("token=a&amp;next=b", message.HtmlBody);
        Assert.Contains("07:00 ngày 12/09/2026 (GMT+7)", message.HtmlBody);
        Assert.Equal("[AgriDrone] Lời mời tham gia Farm <One> với vai trò Chủ doanh nghiệp", message.Subject);
        Assert.DoesNotContain("&lt;", message.Subject);
        Assert.Equal("notification@example.test", message.MessageId);
    }

    [Fact]
    public void WelcomeTemplateEncodesHtmlButKeepsSubjectAsPlainText()
    {
        var renderer = new EmailTemplateRenderer(
            [new TenantWelcomeEmailTemplate()]);

        var message = renderer.Render(
            EmailTemplateKeys.TenantWelcome,
            [new EmailRecipient("owner@example.com", "Owner")],
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.UserName] = "Nguyễn Văn A <Admin>",
                [EmailTemplateVariableKeys.TenantName] = "Farm <One>",
                [EmailTemplateVariableKeys.RoleName] = "Chủ & Doanh nghiệp"
            },
            "welcome@example.test");

        Assert.Contains("Nguyễn Văn A &lt;Admin&gt;", message.HtmlBody);
        Assert.Contains("Farm &lt;One&gt;", message.HtmlBody);
        Assert.Contains("Chủ &amp; Doanh nghiệp", message.HtmlBody);
        Assert.Equal("[AgriDrone] Chào mừng bạn đến với Farm <One>", message.Subject);
        Assert.Contains("Farm <One>", message.TextBody);
        Assert.Equal("welcome@example.test", message.MessageId);
    }

    [Fact]
    public void UnknownTemplateIsRejected()
    {
        var renderer = new EmailTemplateRenderer(
            [new TenantWelcomeEmailTemplate()]);

        var exception = Assert.Throws<EmailTemplateException>(() =>
            renderer.Render(
                "unknown",
                [new EmailRecipient("owner@example.com")],
                new Dictionary<string, string>(),
                "notification@example.test"));

        Assert.Equal("EMAIL_TEMPLATE_NOT_FOUND", exception.Code);
    }

    [Fact]
    public void TemplateSubjectsRemoveLineBreaks()
    {
        var renderer = new EmailTemplateRenderer(
            [new TenantWelcomeEmailTemplate()]);

        var message = renderer.Render(
            EmailTemplateKeys.TenantWelcome,
            [new EmailRecipient("owner@example.com")],
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.UserName] = "Owner",
                [EmailTemplateVariableKeys.TenantName] = "Farm\r\nInjected",
                [EmailTemplateVariableKeys.RoleName] = "Chủ doanh nghiệp"
            },
            "welcome@example.test");

        Assert.DoesNotContain('\r', message.Subject);
        Assert.DoesNotContain('\n', message.Subject);
        Assert.Equal("[AgriDrone] Chào mừng bạn đến với Farm  Injected", message.Subject);
    }
}
