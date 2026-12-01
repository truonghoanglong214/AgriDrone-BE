namespace AgriDrone.Modules.Surveys.Domain;

public static class CancellationDomainErrorCodes
{
    public const string OwnerCancellationDeadlinePassed = "CANCELLATION_DEADLINE_PASSED";
    public const string OwnerCancellationScheduleInconsistent = "OWNER_CANCELLATION_SCHEDULE_INCONSISTENT";
    public const string ReceiptsLessThanRefundsAndReservations = "Cancellation.ReceiptsLessThanRefundsAndReservations";
    public const string RetentionRequiresAcceptableCapture = "Cancellation.RetentionRequiresAcceptableCapture";
    public const string RetentionExceedsAllowedCap = "Cancellation.RetentionExceedsAllowedCap";
    public const string InvalidRefundAmount = "Cancellation.InvalidRefundAmount";
    public const string PolicyDoesNotPermitRefund = "Cancellation.PolicyDoesNotPermitRefund";
    public const string PolicyDoesNotPermitRetention = "Cancellation.PolicyDoesNotPermitRetention";
    public const string RefundObligationAlreadyFinal = "Cancellation.RefundObligationAlreadyFinal";
}
