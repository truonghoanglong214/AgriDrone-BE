using System;
using System.Collections.Generic;
using AgriDrone.Modules.Identity.Application.Abstractions.Services;
using AgriDrone.Modules.Identity.Application.Options;
using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using AgriDrone.SharedKernel.Domain;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Identity.Application.Invitations.EmailDelivery
{
    internal sealed class TenantInvitationEmailDelivery(
    ITenantInvitationRepository invitationRepository,
    ITenantRepository tenantRepository,
    IInvitationTokenService invitationTokenService,
    IEmailSender emailSender,
    IOptions<TenantInvitationOptions> invitationOptions,
    TimeProvider timeProvider)
    : ITenantInvitationEmailDelivery
    {
        private readonly TenantInvitationOptions _options =
            invitationOptions.Value;

        public async Task<Result<TenantInvitationEmailDeliveryResult>>
            DeliverAsync(
                Guid messageTenantId,
                Guid invitationId,
                string plainTextToken,
                CancellationToken cancellationToken)
        {
            var invitation = await invitationRepository.GetByIdAsync(
                invitationId,
                cancellationToken);

            if (invitation is null)
            {
                return Result.Failure<TenantInvitationEmailDeliveryResult>(
                    AppError.NotFound(
                        "TenantInvitation.EmailDelivery.NotFound",
                        $"Invitation '{invitationId}' was not found."));
            }

            if (invitation.TenantId != messageTenantId)
            {
                return Result.Failure<TenantInvitationEmailDeliveryResult>(
                    AppError.Validation(
                        "TenantInvitation.EmailDelivery.ContextMismatch",
                        "Invitation does not belong to the message tenant."));
            }

            if (invitation.Purpose != TenantInvitationPurpose.OwnerProvisioning ||
                invitation.Role != TenantMemberRole.Owner)
            {
                return Result.Success(
                    TenantInvitationEmailDeliveryResult.Skipped(
                        invitation.Id,
                        invitation.Email,
                        "Legacy staff invitations are retired."));
            }

            var expectedTokenHash =
                invitationTokenService.Hash(plainTextToken);

            if (!string.Equals(
                    expectedTokenHash,
                    invitation.TokenHash,
                    StringComparison.Ordinal))
            {
                return Result.Failure<TenantInvitationEmailDeliveryResult>(
                    AppError.Validation(
                        "TenantInvitation.EmailDelivery.TokenMismatch",
                        "Invitation token does not match the stored token hash."));
            }

            if (invitation.Status != TenantInvitationStatus.Pending)
            {
                return Result.Success(
                    TenantInvitationEmailDeliveryResult.Skipped(
                        invitation.Id,
                        invitation.Email,
                        $"Invitation status is {invitation.Status}."));
            }

            var now = timeProvider.GetUtcNow();

            if (now >= invitation.ExpiresAt)
            {
                invitation.MarkExpired(now);

                return Result.Success(
                    TenantInvitationEmailDeliveryResult.Skipped(
                        invitation.Id,
                        invitation.Email,
                        "Invitation has expired."));
            }

            var tenant =
                await tenantRepository.GetByIdIgnoreStatusAsync(
                    invitation.TenantId,
                    cancellationToken);

            if (tenant is null)
            {
                return Result.Failure<TenantInvitationEmailDeliveryResult>(
                    AppError.NotFound(
                        "TenantInvitation.EmailDelivery.TenantNotFound",
                        "The invitation tenant was not found."));
            }

            if (tenant.Status != GeneralStatus.Active)
            {
                return Result.Success(
                    TenantInvitationEmailDeliveryResult.Skipped(
                        invitation.Id,
                        invitation.Email,
                        "The invitation tenant is inactive."));
            }

            var roleDisplayName = GetRoleDisplayName(invitation.Role);
            var acceptUrl = BuildAcceptUrl(plainTextToken);

            await SendInvitationEmailAsync(
                invitation.Id,
                invitation.Email,
                tenant.Name,
                roleDisplayName,
                acceptUrl,
                invitation.ExpiresAt,
                cancellationToken);

            return Result.Success(
                TenantInvitationEmailDeliveryResult.EmailSent(
                    invitation.Id,
                    invitation.Email));
        }

        private string BuildAcceptUrl(string plainTextToken)
        {
            var separator = _options.AcceptUrl.Contains('?')
                ? '&'
                : '?';

            return $"{_options.AcceptUrl}{separator}token=" +
                   Uri.EscapeDataString(plainTextToken);
        }

        private async Task SendInvitationEmailAsync(
            Guid invitationId,
            string email,
            string tenantName,
            string roleDisplayName,
            string acceptUrl,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken)
        {
            var expiresAtDisplay =
                VietnameseEmailFormatting.FormatVietnamDateTime(expiresAt);
            var encodedTenantName =
                VietnameseEmailFormatting.EncodeHtml(tenantName);
            var encodedRole =
                VietnameseEmailFormatting.EncodeHtml(roleDisplayName);
            var encodedAcceptUrl =
                VietnameseEmailFormatting.EncodeHtml(acceptUrl);
            var encodedExpiresAt =
                VietnameseEmailFormatting.EncodeHtml(expiresAtDisplay);
            var sanitizedTenantName =
                VietnameseEmailFormatting.SanitizeSubject(tenantName);

            var innerHtml = $"""
                <p>
                    Bạn đã được mời kích hoạt tài khoản doanh nghiệp
                    <strong>{encodedTenantName}</strong> trên hệ thống <strong>AgriDrone</strong>
                    với vai trò <strong>{encodedRole}</strong>.
                </p>
                <p style="margin:20px 0;">
                    <a href="{encodedAcceptUrl}" style="display:inline-block;background-color:#15803d;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:6px;font-weight:600;">
                        Kích hoạt tài khoản
                    </a>
                </p>
                <p>Liên kết kích hoạt này có hiệu lực đến <strong>{encodedExpiresAt}</strong>.</p>
                """;

            var message = new EmailMessage(
                To: [new EmailRecipient(email)],
                Subject:
                    $"[AgriDrone] Lời mời kích hoạt tài khoản doanh nghiệp {sanitizedTenantName}",
                HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                    "Lời mời kích hoạt tài khoản doanh nghiệp",
                    innerHtml),
                TextBody:
                    $"Bạn đã được mời kích hoạt tài khoản doanh nghiệp {tenantName} với vai trò {roleDisplayName}.{Environment.NewLine}" +
                    $"Kích hoạt tài khoản tại: {acceptUrl}{Environment.NewLine}" +
                    $"Hạn hiệu lực: {expiresAtDisplay}",
                MessageId: $"tenant-invitation-{invitationId:D}@identity.agridrone");

            await emailSender.SendAsync(message, cancellationToken);
        }

        private static string GetRoleDisplayName(TenantMemberRole role) =>
            role == TenantMemberRole.Owner
                ? "Chủ doanh nghiệp"
                : throw new ArgumentOutOfRangeException(
                    nameof(role),
                    role,
                    "Only TenantOwner invitations are delivered.");
    }
}
