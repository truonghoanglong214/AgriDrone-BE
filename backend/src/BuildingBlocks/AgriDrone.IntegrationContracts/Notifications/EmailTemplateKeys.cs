namespace AgriDrone.IntegrationContracts.Notifications;

public static class EmailTemplateKeys
{
    public const string TenantInvitation = "tenant-invitation";

    public const string TenantWelcome = "tenant-welcome";

    public const string SurveyRequestAcknowledgement =
        "survey-request-acknowledgement";

    public const string SurveyRequestRejected =
        "survey-request-rejected";

    public const string SurveyRequestApproved =
        "survey-request-approved";

    public const string SurveyAppointmentProposed =
        "survey-appointment-proposed";

    public const string SurveyAppointmentUpdated =
        "survey-appointment-updated";

    public const string SurveyDepositPaid =
        "survey-deposit-paid";

    public const string SurveyInvoicePaymentDue =
        "survey-invoice-payment-due";

    public const string SurveyOrderCancelled =
        "survey-order-cancelled";

    public const string SurveyCancellationRefunded =
        "survey-cancellation-refunded";

    public const string QualityRefundDecided =
        "quality-refund-decided";

    public const string QualityRefundTransferred =
        "quality-refund-transferred";

    public const string V3SurveyResultReleased = "v3-survey-result-released";
}
