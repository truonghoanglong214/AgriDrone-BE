using AgriDrone.Modules.Identity.Application.Options;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Identity.Application.PasswordReset.EmailDelivery;

internal sealed class PasswordResetEmailDelivery(
    IEmailSender emailSender,
    IOptions<PasswordResetOptions> passwordResetOptions)
    : IPasswordResetEmailDelivery
{
    private readonly PasswordResetOptions _options = passwordResetOptions.Value;

    public Task DeliverAsync(
        string email,
        string fullName,
        string plainTextToken,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        var resetUrl = BuildResetUrl(plainTextToken);
        var expiresAtDisplay = VietnameseEmailFormatting.FormatVietnamDateTime(expiresAt);
        var encodedFullName = VietnameseEmailFormatting.EncodeHtml(fullName);
        var encodedResetUrl = VietnameseEmailFormatting.EncodeHtml(resetUrl);
        var encodedExpiresAt = VietnameseEmailFormatting.EncodeHtml(expiresAtDisplay);

        var innerHtml = $"""
            <p>Xin chào <strong>{encodedFullName}</strong>,</p>
            <p>Hệ thống AgriDrone đã nhận được yêu cầu thiết lập hoặc đặt lại mật khẩu cho tài khoản của bạn.</p>
            <p style="margin:20px 0;">
                <a href="{encodedResetUrl}" style="display:inline-block;background-color:#15803d;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:6px;font-weight:600;">
                    Đặt lại mật khẩu
                </a>
            </p>
            <p>Liên kết này có hiệu lực đến <strong>{encodedExpiresAt}</strong>. Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email này.</p>
            """;

        var message = new EmailMessage(
            To: [new EmailRecipient(email, fullName)],
            Subject: "[AgriDrone] Yêu cầu đặt lại mật khẩu tài khoản AgriDrone",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Đặt lại mật khẩu tài khoản",
                innerHtml),
            TextBody:
                $"Xin chào {fullName},{Environment.NewLine}" +
                $"Vui lòng đặt lại mật khẩu AgriDrone tại: {resetUrl}{Environment.NewLine}" +
                $"Liên kết có hiệu lực đến {expiresAtDisplay}. Nếu bạn không yêu cầu, có thể bỏ qua email này.",
            MessageId: $"password-reset-{Guid.NewGuid():D}@identity.agridrone");

        return emailSender.SendAsync(message, cancellationToken);
    }

    private string BuildResetUrl(string plainTextToken)
    {
        var separator = _options.ResetUrl.Contains('?') ? '&' : '?';

        return $"{_options.ResetUrl}{separator}token={Uri.EscapeDataString(plainTextToken)}";
    }
}
