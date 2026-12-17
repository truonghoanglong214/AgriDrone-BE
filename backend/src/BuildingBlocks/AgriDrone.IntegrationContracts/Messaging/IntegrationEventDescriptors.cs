using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Missions;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.IntegrationContracts.Health;
using AgriDrone.IntegrationContracts.Surveys;

namespace AgriDrone.IntegrationContracts.Messaging;

public static class IntegrationEventDescriptors
{
    public static IntegrationEventDescriptor<PlantHealthPreliminaryResultPublishedV1> PlantHealthPreliminaryResultPublishedV1 { get; } =
        new(IntegrationEventTypes.PlantHealthPreliminaryResultPublishedV1, IntegrationSchemaVersions.V1, RequiresActorId: true);
    public static IntegrationEventDescriptor<PlantHealthPublicationNotificationRequestedV1> PlantHealthPublicationNotificationRequestedV1 { get; } =
        new(IntegrationEventTypes.PlantHealthPublicationNotificationRequestedV1, IntegrationSchemaVersions.V1, RequiresActorId: true);

    public static IntegrationEventDescriptor<TenantInvitationEmailRequestedV1>
        TenantInvitationEmailRequestedV1 { get; } =
        new(
            IntegrationEventTypes.TenantInvitationEmailRequestedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<EmailNotificationRequestedV1>
        EmailNotificationRequestedV1 { get; } =
        new(
            IntegrationEventTypes.EmailNotificationRequestedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: false,
            RequiresTenantId: false);

    public static IntegrationEventDescriptor<MappingCandidatesReadyV4>
        MappingCandidatesReadyV4 { get; } =
        new(
            IntegrationEventTypes.MappingCandidatesReadyV4,
            IntegrationSchemaVersions.V4,
            RequiresActorId: false);

    public static IntegrationEventDescriptor<FarmBaseMapInternallyApprovedV1>
        FarmBaseMapInternallyApprovedV1 { get; } =
        new(
            IntegrationEventTypes.FarmBaseMapInternallyApprovedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<PlantHealthAnalysisReadyV4>
        PlantHealthAnalysisReadyV4 { get; } =
        new(
            IntegrationEventTypes.PlantHealthAnalysisReadyV4,
            IntegrationSchemaVersions.V4,
            RequiresActorId: false);

    public static IntegrationEventDescriptor<ComboAnalysisReadyV1>
        ComboAnalysisReadyV1 { get; } =
        new(
            IntegrationEventTypes.ComboAnalysisReadyV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyRequestApprovedV1>
        SurveyRequestApprovedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyRequestApprovedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyOrderBoundaryVerifiedV1>
        SurveyOrderBoundaryVerifiedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyOrderBoundaryVerifiedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyAppointmentChangedV1>
        SurveyAppointmentChangedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyAppointmentChangedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyOrderPricingConfirmedV2> SurveyOrderPricingConfirmedV2 { get; } =
        new(IntegrationEventTypes.SurveyOrderPricingConfirmedV2, IntegrationSchemaVersions.V2, RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyOrderPricingConfirmedV1>
        SurveyOrderPricingConfirmedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyOrderPricingConfirmedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyPaymentChangedV1>
        SurveyPaymentChangedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyPaymentChangedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: false);

    public static IntegrationEventDescriptor<SurveyReleaseEvaluationRequestedV1>
        SurveyReleaseEvaluationRequestedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyReleaseEvaluationRequestedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: false);

    public static IntegrationEventDescriptor<SurveyBoundaryCaptureChangedV1>
        SurveyBoundaryCaptureChangedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyBoundaryCaptureChangedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<SurveyCaptureStateChangedV1>
        SurveyCaptureStateChangedV1 { get; } =
        new(
            IntegrationEventTypes.SurveyCaptureStateChangedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: true);

    public static IntegrationEventDescriptor<BaselineMissionStartedV1>
        BaselineMissionStartedV1 { get; } =
        new(
            IntegrationEventTypes.BaselineMissionStartedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: false);

    public static IntegrationEventDescriptor<PaidMissionStartedV1>
        PaidMissionStartedV1 { get; } =
        new(
            IntegrationEventTypes.PaidMissionStartedV1,
            IntegrationSchemaVersions.V1,
            RequiresActorId: false);
}
