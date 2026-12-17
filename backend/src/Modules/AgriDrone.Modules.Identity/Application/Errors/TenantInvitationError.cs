using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Identity.Application.Errors;

public static class TenantInvitationError
{
    public static AppError InviteSelfNotAllowed() =>
        AppError.Validation(
            "TenantInvitation.InviteSelfNotAllowed",
            "You cannot invite yourself to the current tenant.");

    public static AppError UserAlreadyMember() =>
        AppError.Conflict(
            "TenantInvitation.UserAlreadyMember",
            "The invited user is already a member of the current tenant.");

    public static AppError AlreadyPending() =>
        AppError.Conflict(
            "TenantInvitation.AlreadyPending",
            "An active invitation already exists for this email address.");

    public static AppError OwnerAlreadyAssigned() =>
        AppError.Conflict(
            "TenantInvitation.OwnerAlreadyAssigned",
            "The tenant already has an active owner.");

    public static AppError OwnerProvisioningAlreadyPending() =>
        AppError.Conflict(
            "TenantInvitation.OwnerProvisioningAlreadyPending",
            "The tenant already has an active owner provisioning request.");

    public static AppError InvalidOrExpired() =>
        AppError.Validation(
            "TenantInvitation.InvalidOrExpired",
            "The invitation is invalid, expired, or has already been used.");

    public static AppError RegistrationDetailsRequired() =>
        AppError.Validation(
            "TenantInvitation.RegistrationDetailsRequired",
            "Full name and a password of at least 8 characters are required for a new user.");

    public static AppError PhoneNumberRequired() =>
        AppError.Validation(
            "TenantInvitation.PhoneNumberRequired",
            "A Vietnamese phone number (10 to 11 digits) is required to activate your account.");

    public static AppError InvalidPhoneNumber() =>
        AppError.Validation(
            "TenantInvitation.InvalidPhoneNumber",
            "Phone number must be a valid Vietnamese number (10 to 11 digits starting with '0', '+84', or '84').");

    public static AppError UserInactive() =>
        AppError.Conflict(
            "TenantInvitation.UserInactive",
            "The invited user account is not active.");
}
