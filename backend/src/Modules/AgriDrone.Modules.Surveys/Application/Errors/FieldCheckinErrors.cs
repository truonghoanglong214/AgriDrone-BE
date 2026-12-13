using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Surveys.Application.Errors;

public static class FieldCheckinErrors
{
    public const string PolicyNotConfiguredCode = "FIELD_CHECKIN_POLICY_NOT_CONFIGURED";
    public const string FieldCheckinRequiredCode = "FIELD_CHECKIN_REQUIRED";
    public const string ChallengeInvalidCode = "FIELD_CHECKIN_CHALLENGE_INVALID";
    public const string LimitReachedCode = "FIELD_CHECKIN_LIMIT_REACHED";
    public const string FarmLocationNotConfiguredCode = "FARM_LOCATION_NOT_CONFIGURED";
    public const string OperationConflictCode = "OPERATION_CONFLICT";
    public const string CaptureGateClosedCode = "CAPTURE_GATE_CLOSED";
    public const string StageUnsupportedCode = "FIELD_CHECKIN_STAGE_UNSUPPORTED";
    public const string ImageInvalidCode = "FIELD_CHECKIN_IMAGE_INVALID";
    public const string HashMismatchCode = "FIELD_CHECKIN_HASH_MISMATCH";
    public const string TimeSkewCode = "FIELD_CHECKIN_TIME_SKEW";
    public const string CapturedBeforeChallengeCode = "FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE";
    public const string MockLocationRejectedCode = "FIELD_CHECKIN_MOCK_LOCATION_REJECTED";
    public const string GpsAccuracyTooLowCode = "FIELD_CHECKIN_GPS_ACCURACY_TOO_LOW";
    public const string OutOfRangeCode = "FIELD_CHECKIN_OUT_OF_RANGE";

    public static AppError PolicyNotConfigured() => AppError.Conflict(
        PolicyNotConfiguredCode,
        "Chưa có chính sách xác minh hiện trường (FieldCheckinPolicy) đang hiệu lực.");

    public static AppError FieldCheckinRequired() => AppError.Conflict(
        FieldCheckinRequiredCode,
        "Cần hoàn tất check-in chụp ảnh hiện trường kèm vị trí GPS trên ứng dụng Mobile trước khi bắt đầu bay.");

    public static AppError ChallengeInvalid(string? description = null) => AppError.Conflict(
        ChallengeInvalidCode,
        description ?? "Phiên chụp ảnh đã hết hạn hoặc đã sử dụng; cần mở phiên mới để chụp lại.");

    public static AppError LimitReached(int maxEvidences) => AppError.Conflict(
        LimitReachedCode,
        $"Đã đạt giới hạn tối đa {maxEvidences} ảnh check-in cho phép trên lần bay này theo chính sách.");

    public static AppError FarmLocationNotConfigured() => AppError.Conflict(
        FarmLocationNotConfiguredCode,
        "Nông trại chưa có ranh giới duyệt hoặc tọa độ tâm để đối chiếu vị trí.");

    public static AppError OperationConflict(string? description = null) => AppError.Conflict(
        OperationConflictCode,
        description ?? "operationId đã được sử dụng cho ảnh hoặc stage khác.");

    public static AppError CaptureGateClosed(string? description = null) => AppError.Conflict(
        CaptureGateClosedCode,
        description ?? "Ngoài ngày hẹn bay đã xác nhận hoặc đơn chưa đủ điều kiện tiền cọc.");

    public static AppError StageUnsupported(string? stage = null) => AppError.Validation(
        StageUnsupportedCode,
        string.IsNullOrWhiteSpace(stage)
            ? "Stage không được hỗ trợ ở phiên bản hiện tại (chỉ nhận PRE_FLIGHT_CHECKIN)."
            : $"Stage '{stage}' không được hỗ trợ ở phiên bản hiện tại (chỉ nhận PRE_FLIGHT_CHECKIN).");

    public static AppError ImageInvalid(string? description = null) => AppError.Validation(
        ImageInvalidCode,
        description ?? "Tệp rỗng, vượt giới hạn dung lượng theo chính sách hoặc không phải ảnh JPEG/PNG hợp lệ.");

    public static AppError HashMismatch() => AppError.Validation(
        HashMismatchCode,
        "SHA-256 ảnh tải lên không khớp với mã băm từ thiết bị.");

    public static AppError TimeSkew(string? description = null) => AppError.Validation(
        TimeSkewCode,
        description ?? "Thời gian chụp trên thiết bị vượt quá dung sai hoặc tuổi ảnh tối đa theo chính sách.");

    public static AppError CapturedBeforeChallenge() => AppError.Validation(
        CapturedBeforeChallengeCode,
        "Ảnh có thời điểm chụp trước khi máy chủ cấp mã thách thức (nonce).");

    public static AppError MockLocationRejected() => AppError.Validation(
        MockLocationRejectedCode,
        "Phát hiện thiết bị đang bật vị trí giả lập (Mock GPS).");

    public static AppError GpsAccuracyTooLow(double accuracyMeters, double maxAllowedMeters) => AppError.Validation(
        GpsAccuracyTooLowCode,
        $"Tín hiệu GPS quá yếu (sai số {accuracyMeters:F1} m vượt ngưỡng cho phép {maxAllowedMeters:F1} m).");

    public static AppError OutOfRange(double distanceMeters, double allowedRadiusMeters) => AppError.Validation(
        OutOfRangeCode,
        $"Vị trí chụp cách nông trại {distanceMeters:F1} m, vượt bán kính cho phép {allowedRadiusMeters:F1} m.");
}
