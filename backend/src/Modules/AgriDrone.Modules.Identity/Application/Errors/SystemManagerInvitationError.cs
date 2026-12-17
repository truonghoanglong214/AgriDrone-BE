using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Identity.Application.Errors;

public static class SystemManagerInvitationError
{
    public static AppError AlreadyPending() =>
        AppError.Conflict(
            "SystemManagerInvitation.AlreadyPending",
            "An active System Manager invitation already exists for this email.");

    public static AppError InvalidOrExpired() =>
        AppError.Validation(
            "SystemManagerInvitation.InvalidOrExpired",
            "The invitation is invalid, expired, or has already been used.");

    public static AppError RegistrationDetailsRequired() =>
        AppError.Validation(
            "SystemManagerInvitation.RegistrationDetailsRequired",
            "Full name and a password of at least 8 characters are required.");

    public static AppError PhoneNumberRequired() =>
        AppError.Validation(
            "SystemManagerInvitation.PhoneNumberRequired",
            "A Vietnamese phone number (10 to 11 digits) is required to activate your account.");

    public static AppError InvalidPhoneNumber() =>
        AppError.Validation(
            "SystemManagerInvitation.InvalidPhoneNumber",
            "Phone number must be a valid Vietnamese number (10 to 11 digits starting with '0', '+84', or '84').");

    public static AppError AlreadySystemManager() =>
        AppError.Conflict(
            "SystemManagerInvitation.AlreadySystemManager",
            "The user is already registered as a System Manager.");

    public static AppError UserInactive() =>
        AppError.Conflict(
            "SystemManagerInvitation.UserInactive",
            "The invited user account is inactive.");
}