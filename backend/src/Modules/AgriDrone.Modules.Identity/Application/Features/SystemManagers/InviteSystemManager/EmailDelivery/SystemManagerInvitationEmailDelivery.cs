using AgriDrone.Modules.Identity.Application.Options;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Identity.Application.Features.SystemManagers.EmailDelivery;

internal sealed class SystemManagerInvitationEmailDelivery(
    IEmailSender emailSender,
    IOptions<SystemManagerInvitationOptions> invitationOptions)
    : ISystemManagerInvitationEmailDelivery
{
    private readonly SystemManagerInvitationOptions _options =
        invitationOptions.Value;

    public Task DeliverAsync(
        string email,
        string plainTextToken,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        var separator = _options.AcceptUrl.Contains('?') ? '&' : '?';

        var actionUrl =
            $"{_options.AcceptUrl}{separator}token=" +
            Uri.EscapeDataString(plainTextToken);

        var expiresAtDisplay =
            VietnameseEmailFormatting.FormatVietnamDateTime(expiresAt);
        var encodedEmail = VietnameseEmailFormatting.EncodeHtml(email);
        var encodedUrl = VietnameseEmailFormatting.EncodeHtml(actionUrl);
        var encodedExpiry =
            VietnameseEmailFormatting.EncodeHtml(expiresAtDisplay);

        var innerHtml = $"""
            <p>Xin chào <strong>{encodedEmail}</strong>,</p>
            <p>
                Quản trị viên hệ thống đã mời bạn tham gia <strong>AgriDrone</strong>
                với vai trò <strong>Quản lý vận hành</strong>.
            </p>
            <p style="margin:20px 0;">
                <a href="{encodedUrl}" style="display:inline-block;background-color:#15803d;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:6px;font-weight:600;">
                    Chấp nhận lời mời
                </a>
            </p>
            <p>Liên kết lời mời này có hiệu lực đến <strong>{encodedExpiry}</strong>.</p>
            """;

        var message = new EmailMessage(
            To: [new EmailRecipient(email)],
            Subject: "[AgriDrone] Lời mời tham gia vai trò Quản lý vận hành",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Lời mời tham gia Quản lý vận hành",
                innerHtml),
            TextBody:
                $"Xin chào {email},{Environment.NewLine}" +
                $"Quản trị viên hệ thống đã mời bạn tham gia AgriDrone với vai trò Quản lý vận hành.{Environment.NewLine}" +
                $"Chấp nhận lời mời tại: {actionUrl}{Environment.NewLine}" +
                $"Hạn hiệu lực: {expiresAtDisplay}",
            MessageId: $"system-manager-invitation-{Guid.NewGuid():D}@identity.agridrone");

        return emailSender.SendAsync(message, cancellationToken);
    }
}
