using AgriDrone.IntegrationContracts.Farms;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Missions;
using AgriDrone.Modules.Surveys.Application.Abstractions.Messaging;
using AgriDrone.Modules.Surveys.Application.Abstractions.Approvals;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Abstractions.Requests;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Services;
using AgriDrone.Modules.Surveys.Application.Features.Approvals.Common;
using AgriDrone.Modules.Surveys.Application.Features.Approvals.ApproveSurveyRequest;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.Modules.Surveys.Infrastructure.Approvals;
using AgriDrone.Modules.Surveys.Infrastructure.Health;
using AgriDrone.Modules.Surveys.Infrastructure.Messaging;
using AgriDrone.Modules.Surveys.Infrastructure.Messaging.Consumers;
using AgriDrone.Modules.Surveys.Infrastructure.Payments;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence.Repositories;
using AgriDrone.Modules.Surveys.Infrastructure.Pricing;
using AgriDrone.Modules.Surveys.Infrastructure.Queries;
using AgriDrone.Modules.Surveys.Infrastructure.Requests;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Messaging;
using AgriDrone.SharedInfrastructure.Messaging.Consumers;
using AgriDrone.SharedInfrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace AgriDrone.Modules.Surveys;

public static class DependencyInjection
{
    public static IServiceCollection AddSurveysModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetRequiredAgriDroneConnectionString();
        var translator = UpperSnakeCaseNameTranslator.Instance;

        services.AddDbContext<SurveysDbContext>((serviceProvider, options) =>
        {
            var dataSource = serviceProvider.GetService<NpgsqlDataSource>();
            if (dataSource is not null)
            {
                options.UseNpgsql(
                    dataSource,
                    npgsql => ConfigureSurveysNpgsql(npgsql, translator));
            }
            else
            {
                options.UseNpgsql(
                    connectionString,
                    npgsql => ConfigureSurveysNpgsql(npgsql, translator));
            }
        });

        services.AddScoped<ISurveysUnitOfWork>(serviceProvider =>
            serviceProvider.GetRequiredService<SurveysDbContext>());
        services.AddScoped<ISurveyServiceRepository, SurveyServiceRepository>();
        services.AddScoped<IBusinessPolicyRepository, BusinessPolicyRepository>();
        services.AddScoped<ISurveyPricingConfigRepository, SurveyPricingConfigRepository>();
        services.AddScoped<ISurveyRequestRepository, SurveyRequestRepository>();
        services.AddScoped<ISpatialPolicyRepository, SpatialPolicyRepository>();
        services.AddScoped<ISurveyIntegrationOutbox, SurveyIntegrationOutbox>();
        services.AddScoped<ISurveyCatalogueQueries, SurveyCatalogueQueries>();
        services.AddScoped<AgriDrone.Modules.Surveys.Application.Abstractions.Results.ISurveyComboPendingReadPort, AgriDrone.Modules.Surveys.Infrastructure.Persistence.Ports.SurveyComboPendingReadPort>();
        services.AddScoped<AgriDrone.Modules.Surveys.Application.Features.Reports.IMonthlyFinancialReportQuery, MonthlyFinancialReportQuery>();
        services.AddScoped<ISurveyRequestQueries, SurveyRequestQueries>();
        services.AddScoped<ISurveyOrderArchiveReferenceQuery, SurveyOrderArchiveReferenceQuery>();
        services.AddScoped<ISurveyRequestIdempotencyResolver, SurveyRequestIdempotencyResolver>();
        services.AddOptions<SurveyPaymentProviderOptions>()
            .Bind(configuration.GetSection(SurveyPaymentProviderOptions.SectionName))
            .ValidateOnStart();
        services.AddMemoryCache();
        services.AddOptions<GeoapifyOptions>()
            .Bind(configuration.GetSection(GeoapifyOptions.SectionName));
        services.AddOptions<SurveyPricingEstimateOptions>()
            .Bind(configuration.GetSection(SurveyPricingEstimateOptions.SectionName));
        services.AddHttpClient<IDrivingDistanceService, GeoapifyDrivingDistanceService>(
            (serviceProvider, client) =>
            {
                var geoapifyOptions = serviceProvider
                    .GetRequiredService<IOptions<GeoapifyOptions>>()
                    .Value;
                var baseUrl = string.IsNullOrWhiteSpace(geoapifyOptions.BaseUrl)
                    ? "https://api.geoapify.com"
                    : geoapifyOptions.BaseUrl.Trim();
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(geoapifyOptions.TimeoutSeconds, 2, 15));
            });
        services.AddHttpClient<IAddressGeocodingService, GeoapifyAddressGeocodingService>(
            (serviceProvider, client) =>
            {
                var geoapifyOptions = serviceProvider
                    .GetRequiredService<IOptions<GeoapifyOptions>>()
                    .Value;
                var baseUrl = string.IsNullOrWhiteSpace(geoapifyOptions.BaseUrl)
                    ? "https://api.geoapify.com"
                    : geoapifyOptions.BaseUrl.Trim();
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(geoapifyOptions.TimeoutSeconds, 2, 15));
            });
        services.AddSingleton<IValidateOptions<SurveyPaymentProviderOptions>,
            SurveyPaymentProviderOptionsValidator>();
        services.AddScoped<ISurveyPaymentGateway, SurveyPaymentGateway>();
        services.AddScoped<IQualityRefundWorkflow, QualityRefundWorkflow>();
        services.AddScoped<ISurveyPaymentCallbackVerifier,
            SurveyPaymentCallbackVerifier>();
        var dataProtectionAppName = configuration["DataProtection:ApplicationName"]?.Trim();
        if (string.IsNullOrWhiteSpace(dataProtectionAppName))
        {
            dataProtectionAppName = "AgriDrone";
        }

        var dataProtectionBuilder = services.AddDataProtection()
            .SetApplicationName(dataProtectionAppName);

        var configuredKeyRingPath = configuration["DataProtection:KeyRingPath"]?.Trim();
        var effectiveKeyRingPath = string.IsNullOrWhiteSpace(configuredKeyRingPath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } localAppData
                    ? localAppData
                    : Path.GetTempPath(),
                "AgriDrone",
                "DataProtectionKeys")
            : configuredKeyRingPath;
        Directory.CreateDirectory(effectiveKeyRingPath);
        dataProtectionBuilder.PersistKeysToFileSystem(new DirectoryInfo(effectiveKeyRingPath));

        services.AddSingleton<ITrackingTokenProtector, TrackingTokenProtector>();
        services.AddSingleton<IBalanceCheckoutTokenService, BalanceCheckoutTokenService>();
        services.AddSingleton<ISurveyRequestNumberGenerator, SurveyRequestNumberGenerator>();
        services.AddSingleton<
            ISurveyApprovalNumberGenerator,
            SurveyApprovalNumberGenerator>();
        services.AddScoped<ISurveyApprovalPrerequisiteResolver,
            SurveyApprovalPrerequisiteResolver>();
        services.AddScoped<ISurveyRequestKindApprovalOrchestrator,
            NewCustomerApprovalOrchestrator>();
        services.AddScoped<ISurveyRequestKindApprovalOrchestrator,
            ExistingTenantNewFarmApprovalOrchestrator>();
        services.AddScoped<ISurveyRequestKindApprovalOrchestrator,
            ExistingFarmSurveyApprovalOrchestrator>();

        // Integration Event Consumers for Lifecycle Synchronization
        services.AddScoped<
            IIntegrationMessageHandler<BaselineMissionStartedV1>,
            BaselineMissionStartedHandler>();
        services.AddIntegrationConsumer<BaselineMissionStartedProcessor>(
            IntegrationConsumerNames.Be1BaselineMissionStartedV1);

        services.AddScoped<
            IIntegrationMessageHandler<PaidMissionStartedV1>,
            PaidMissionStartedHandler>();
        services.AddIntegrationConsumer<PaidMissionStartedProcessor>(
            IntegrationConsumerNames.Be1PaidMissionStartedV1);

        services.TryAddSingleton(TimeProvider.System);

        var assembly = typeof(DependencyInjection).Assembly;
        services.AddMediatR(mediatR =>
            mediatR.RegisterServicesFromAssembly(assembly));
        services.AddValidatorsFromAssembly(
            assembly,
            includeInternalTypes: true);

        services.AddHealthChecks()
            .AddCheck<SurveysDatabaseReadinessHealthCheck>(
                "surveys-database",
                tags: ["ready"]);

        return services;
    }

    private static void ConfigureSurveysNpgsql(
        NpgsqlDbContextOptionsBuilder npgsql,
        INpgsqlNameTranslator translator)
    {
        npgsql.UseNetTopologySuite();
        npgsql.MapEnum<ContractScope>("contract_scope", "system", translator);
        npgsql.MapEnum<SurveyServiceType>("survey_service_type", "system", translator);
        npgsql.MapEnum<SurveyServiceStatus>("survey_service_status", "system", translator);
        npgsql.MapEnum<SurveyRequestKind>("survey_request_kind", "system", translator);
        npgsql.MapEnum<SurveyRequestStatus>("survey_request_status", "system", translator);
        npgsql.MapEnum<SurveyReviewDecision>("survey_review_decision", "system", translator);
        npgsql.MapEnum<SurveyOrderStatus>("survey_order_status", "system", translator);
        npgsql.MapEnum<SurveyOrderManagerAssignmentStatus>("survey_order_manager_assignment_status", "system", translator);
        npgsql.MapEnum<ManagerDeadlineOverrunKind>("manager_deadline_overrun_kind", "system", translator);
        npgsql.MapEnum<ManagerDeadlineOverrunReviewStatus>("manager_deadline_overrun_review_status", "system", translator);
        npgsql.MapEnum<FieldCheckinOutOfRangeMode>("field_checkin_out_of_range_mode", "system", translator);
        npgsql.MapEnum<CaptureFieldEvidenceStage>("capture_field_evidence_stage", "system", translator);
        npgsql.MapEnum<CaptureFieldEvidenceVerificationStatus>("capture_field_evidence_verification_status", "system", translator);
        npgsql.MapEnum<CaptureAttemptStatus>("capture_attempt_status", "system", translator);
        npgsql.MapEnum<CaptureInputManifestStatus>("capture_input_manifest_status", "system", translator);
        npgsql.MapEnum<SurveyDepositObligationStatus>("survey_deposit_obligation_status", "system", translator);
        npgsql.MapEnum<CancellationDecisionKind>("cancellation_decision_kind", "system", translator);
        npgsql.MapEnum<SurveyRefundOriginKind>("survey_refund_origin_kind", "system", translator);
        npgsql.MapEnum<SurveyRefundObligationStatus>("survey_refund_obligation_status", "system", translator);
        npgsql.MapEnum<SurveyScopeType>("survey_scope_type", "system", translator);
        npgsql.MapEnum<SurveyPoleCountSource>("survey_pole_count_source", "system", translator);
        npgsql.MapEnum<SurveyAppointmentPurpose>("survey_appointment_purpose", "system", translator);
        npgsql.MapEnum<SurveyAppointmentStatus>("survey_appointment_status", "system", translator);
        npgsql.MapEnum<SurveyPaymentStatus>("survey_payment_status", "system", translator);
        npgsql.MapEnum<SurveyResultStatus>("survey_result_status", "system", translator);
        npgsql.MapEnum<AuditActorType>("audit_actor_type", "system", translator);
    }
}
