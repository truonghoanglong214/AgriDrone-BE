namespace AgriDrone.IntegrationContracts.Messaging
{
    public static class IntegrationEventTypes
    {
        public const string PlantHealthPreliminaryResultPublishedV1 = "health.preliminary-result-published.v1";
        public const string PlantHealthPublicationNotificationRequestedV1 = "health.publication-notification-requested.v1";

        public const string TenantInvitationEmailRequestedV1 =
            "identity.tenant-invitation-email-requested.v1";

        public const string EmailNotificationRequestedV1 =
            "notification.email-requested.v1";

        public const string MappingCandidatesReadyV4 =
            "mapping.candidates-ready.v4";

        public const string FarmBaseMapInternallyApprovedV1 =
            "farm.base-map.internally-approved.v1";

        public const string PlantHealthAnalysisReadyV4 =
            "health.analysis-ready.v4";

        public const string ComboAnalysisReadyV1 =
            "survey.combo-analysis-ready.v1";

        public const string SurveyRequestApprovedV1 =
            "survey.request-approved.v1";

        public const string SurveyOrderBoundaryVerifiedV1 =
            "survey.order-boundary-verified.v1";

        public const string SurveyAppointmentChangedV1 =
            "survey.appointment-changed.v1";

        public const string SurveyOrderPricingConfirmedV2 = "survey.order-pricing-confirmed.v2";

        public const string SurveyOrderPricingConfirmedV1 =
            "survey.order-pricing-confirmed.v1";

        public const string SurveyPaymentChangedV1 =
            "survey.payment-changed.v1";

        public const string SurveyBoundaryCaptureChangedV1 =
            "survey.boundary-capture-changed.v1";

        public const string SurveyCaptureStateChangedV1 =
            "survey.capture-state-changed.v1";

        public const string SurveyReleaseEvaluationRequestedV1 =
            "survey.release-evaluation-requested.v1";

        public const string BaselineMissionStartedV1 =
            "mission.baseline-started.v1";

        public const string PaidMissionStartedV1 =
            "mission.paid-started.v1";
    }
}
