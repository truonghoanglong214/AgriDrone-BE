using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Surveys.Application.Errors;

public static class ManagerFlightDeadlineErrors
{
    public const string PolicyNotConfiguredCode = "MANAGER_FLIGHT_DEADLINE_POLICY_NOT_CONFIGURED";
    public const string OverrideNotAllowedCode = "MANAGER_FLIGHT_DEADLINE_OVERRIDE_NOT_ALLOWED";
    public const string DaysOutOfRangeCode = "MANAGER_FLIGHT_DEADLINE_DAYS_OUT_OF_RANGE";
    public const string DeadlineExceededCode = "MANAGER_FLIGHT_DEADLINE_EXCEEDED";
    public const string OverrunEvidenceRequiredCode = "MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED";
    public const string EvidenceInvalidCode = "MANAGER_DEADLINE_EVIDENCE_INVALID";

    public static AppError PolicyNotConfigured() => AppError.Conflict(
        PolicyNotConfiguredCode,
        "Chưa có chính sách hạn bay manager (ManagerFlightDeadlinePolicy) đang hiệu lực. Vui lòng liên hệ SystemAdmin cấu hình chính sách trước khi duyệt hoặc gán đơn.");

    public static AppError OverrideNotAllowed(string description) => AppError.Validation(
        OverrideNotAllowedCode,
        description);

    public static AppError DaysOutOfRange(string description) => AppError.Validation(
        DaysOutOfRangeCode,
        description);

    public static AppError DeadlineExceeded(string description) => AppError.Conflict(
        DeadlineExceededCode,
        description);

    public static AppError OverrunEvidenceRequired(string description) => AppError.Conflict(
        OverrunEvidenceRequiredCode,
        description);

    public static AppError EvidenceInvalid(string description) => AppError.Validation(
        EvidenceInvalidCode,
        description);
}
