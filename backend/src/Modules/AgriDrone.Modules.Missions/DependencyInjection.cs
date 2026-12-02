using AgriDrone.Modules.Missions.Application.Abstractions.Missions;
using AgriDrone.IntegrationContracts.Farms;
using AgriDrone.IntegrationContracts.Health;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Application.Abstractions;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.MissionPlanning;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.Modules.Missions.Application.Abstractions.Telemetry;
using AgriDrone.Modules.Missions.Domain.Drones;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.Modules.Missions.Domain.Telemetry;
using AgriDrone.Modules.Missions.Infrastructure.Integration;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using AgriDrone.Modules.Missions.Infrastructure.Queries;
using AgriDrone.Modules.Missions.Infrastructure.Repositories;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Messaging;
using AgriDrone.SharedInfrastructure.Messaging.Consumers;
using AgriDrone.SharedInfrastructure.Persistence;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Application.Features.Processing;
using AgriDrone.Modules.Missions.Infrastructure.Processing;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;


namespace AgriDrone.Modules.Missions;

public static class DependencyInjection
{
    public static IServiceCollection AddMissionsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetRequiredAgriDroneConnectionString();
        var translator = UpperSnakeCaseNameTranslator.Instance;

        services.AddDbContext<MissionsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql
                    .UseNetTopologySuite()
                    .MapEnum<DroneStatus>("drone_status", "system", translator)
                    .MapEnum<MissionType>("mission_type", "system", translator)
                    .MapEnum<MissionPurpose>("mission_purpose", "system", translator)
                    .MapEnum<MissionStatus>("mission_status", "system", translator)
                    .MapEnum<PreflightChecklistDefinitionStatus>(
                        "preflight_checklist_definition_status",
                        "system",
                        translator)
                    .MapEnum<MissionPreflightChecklistStatus>(
                        "mission_preflight_checklist_status",
                        "system",
                        translator)
                    .MapEnum<ProcessingStatus>("processing_status", "system", translator)
                    .MapEnum<MediaType>("media_type", "system", translator)
                    .MapEnum<MediaStorageStatus>("media_storage_status", "system", translator)
                    .MapEnum<MissionMediaRole>("mission_media_role", "system", translator)
                    .MapEnum<AltitudeReference>("altitude_reference", "system", translator)
                    .MapEnum<AiModelType>("ai_model_type", "system", translator)
                    .MapEnum<AiJobType>("ai_job_type", "system", translator)
                    .MapEnum<AiJobStatus>("ai_job_status", "system", translator)
                    .MapEnum<ThresholdProfileStatus>(
                        "threshold_profile_status",
                        "system",
                        translator)
                    .MapEnum<ObservationReviewStatus>(
                        "observation_review_status",
                        "system",
                        translator)
                    .MapEnum<AuditActorType>(
                        "audit_actor_type",
                        "system",
                        translator)
                    .MapEnum<MatchStrategy>("match_strategy", "system", translator)));
        services.AddScoped<IMissionsUnitOfWork>(
                serviceProvider =>
                    serviceProvider.GetRequiredService<MissionsDbContext>());
        services.AddScoped<IMissionPlantGpsStore, MissionPlantGpsStore>();
        services.AddScoped<IMissionPlantGpsPublisher, MissionPlantGpsPublisher>();
        services.AddScoped<IMissionPlantHealthPublisher, MissionPlantHealthPublisher>();
        services.AddScoped<IMissionComboAnalysisPublisher, MissionComboAnalysisPublisher>();
        services.AddScoped<IPlantHealthSourceContextQuery, PlantHealthSourceContextQuery>();
        services.AddScoped<IPlantHealthReadQueries, PlantHealthReadQueries>();
        services.AddScoped<ILegacyPlantHealthObservationStore, LegacyPlantHealthObservationStore>();
        services.AddScoped<ILegacyPlantHealthPlantStore, LegacyPlantHealthPlantStore>();
        services.AddScoped<ILegacyPlantHealthZoneStore, LegacyPlantHealthZoneStore>();
        services.AddScoped<IComboInferencePolicyQueries, ComboInferencePolicyQueries>();
        services.AddScoped<IComboInferencePolicyPersistence, ComboInferencePolicyPersistence>();
        services.AddScoped<IComboAnalysisSourceContextQuery, ComboAnalysisSourceContextQuery>();
        services.AddScoped<IMissionStartedOutbox, MissionStartedOutbox>();

        services.AddScoped<
            IDroneRepository,
            DroneRepository>();
        services.AddScoped<IDroneMaintenanceRepository, DroneMaintenanceRepository>();
        services.AddScoped<
            IDroneRegistryUniquenessQuery,
            DroneRepository>();

        services.AddScoped<
            IDroneQueries,
            DroneQueries>();

        services.TryAddScoped<
            ISurveyOrderCommercialSnapshotQuery,
            UnavailableSurveyOrderCommercialSnapshotQuery>();
        services.TryAddScoped<
            ISurveyOrderOperationalContextQuery,
            UnavailableSurveyOrderOperationalContextQuery>();
        services.TryAddScoped<
            ISurveyOrderOperationalContextV3Query,
            UnavailableSurveyOrderOperationalContextQuery>();
        services.TryAddScoped<
            ISurveyOrderOperationalContextV4Query,
            UnavailableSurveyOrderOperationalContextQuery>();
        services.TryAddScoped<
            ISurveyOrderMissionPlanningQuery,
            SurveyOrderMissionPlanningQuery>();

        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(mediatR =>
            mediatR.RegisterServicesFromAssembly(assembly));
        services.AddValidatorsFromAssembly(
            assembly,
            includeInternalTypes: true);

        services.AddScoped<
            IIntegrationMessageHandler<ZoneMapPublishedV1>,
            ZoneMapPublishedHandler>();
        services.AddIntegrationConsumer<ZoneMapPublishedProcessor>(
            IntegrationConsumerNames.Be2ZoneMapPublishedV1);

        services.AddScoped<
            IIntegrationMessageHandler<FarmBaseMapPublishedV2>,
            FarmBaseMapPublishedV2Handler>();
        services.AddIntegrationConsumer<FarmBaseMapPublishedV2Processor>(
            IntegrationConsumerNames.Be2FarmBaseMapPublishedV2);

        services.AddScoped<
            IIntegrationMessageHandler<FarmBaseMapInternallyApprovedV1>,
            FarmBaseMapInternallyApprovedV1Handler>();
        services.AddIntegrationConsumer<FarmBaseMapInternallyApprovedV1Processor>(
            IntegrationConsumerNames.Be2FarmBaseMapInternallyApprovedV1);
        services.AddScoped<IIntegrationMessageHandler<PlantHealthPreliminaryResultPublishedV1>, PlantHealthPreliminaryResultPublishedHandler>();
        services.AddIntegrationConsumer<PlantHealthPreliminaryResultPublishedProcessor>(IntegrationConsumerNames.Be2PlantHealthPreliminaryResultPublishedV1);

        services.AddScoped<
            IIntegrationMessageHandler<HealthReviewStateChangedV1>,
            HealthReviewStateChangedHandler>();

        services.AddScoped<
            IDroneMissionRepository, DroneMissionRepository>();
        services.AddScoped<IMissionFieldNoteRepository, MissionFieldNoteRepository>();
        services.AddScoped<
            IPreflightChecklistRepository,
            PreflightChecklistRepository>();

        services.AddScoped<
            IMissionQueries, MissionQueries>();

        services.AddScoped<
            IMissionArchiveReferenceQuery,
            MissionArchiveReferenceQuery>();

        services.AddIntegrationConsumer<
            HealthReviewStateChangedProcessor>(
            IntegrationConsumerNames
                .Be2HealthReviewStateChangedV1);

        services.AddScoped<
            IMediaUploadSessionRepository, MediaUploadSessionRepository>();

        services.AddScoped<
            IMissionMediaRepository, MissionMediaRepository>();
        services.AddScoped<IMissionMediaQueries, MissionMediaQueries>();

        services.AddScoped<
            IMissionTelemetryRepository, MissionTelemetryRepository>();

        services.AddScoped<
            IMissionUploadReadinessQueries, MissionUploadReadinessQueries>();

        services.AddSingleton<IMissionProcessingQueue, MissionProcessingQueue>();
        services.AddScoped<IMissionProcessor, MissionProcessor>();
        services.AddHostedService<MissionProcessingBackgroundService>();
        services.AddScoped<MissionImageJobStore>();
        services.AddScoped<IMissionImageJobStore>(serviceProvider =>
            serviceProvider.GetRequiredService<MissionImageJobStore>());
        services.AddScoped<IMissionImageJobTransaction, MissionImageJobTransaction>();
        services.AddScoped<IMissionDiseaseJobDataAccess, MissionDiseaseJobDataAccess>();
        services.AddScoped<IMissionDiseaseJobProcessor, MissionDiseaseJobProcessor>();
        services.AddHostedService<MissionImageJobWorker>();

        return services;
    }
}
