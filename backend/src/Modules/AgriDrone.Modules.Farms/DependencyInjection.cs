using AgriDrone.IntegrationContracts.Farms;
using AgriDrone.Modules.Farms.Application.Abstractions.Boundaries;
using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Abstractions.Persistence;
using AgriDrone.Modules.Farms.Application.Abstractions.Queries;
using AgriDrone.Modules.Farms.Application.Policies;
using AgriDrone.Modules.Farms.Application.Provisioning;
using AgriDrone.Modules.Farms.Application.Services;
using AgriDrone.Modules.Farms.Infrastructure.Boundaries;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Zones;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using AgriDrone.Modules.Farms.Infrastructure.Queries;
using AgriDrone.Modules.Farms.Infrastructure.Repositories;
using AgriDrone.Modules.Farms.Infrastructure.Zones;
using AgriDrone.Modules.Farms.Application.Abstractions.Zones;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Persistence;
using AgriDrone.SharedKernel.Domain;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgriDrone.Modules.Farms;

public static class DependencyInjection
{
    public static IServiceCollection AddFarmsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetRequiredAgriDroneConnectionString();
        var translator = UpperSnakeCaseNameTranslator.Instance;

        services.AddDbContext<FarmsDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql
                    .UseNetTopologySuite()
                    .MapEnum<GeneralStatus>("general_status", "system", translator)
                    .MapEnum<MapVersionStatus>("map_version_status", "system", translator)
                    .MapEnum<FarmBaseMapStatus>("farm_base_map_status", "system", translator)
                    .MapEnum<FarmBoundaryStatus>("farm_boundary_status", "system", translator)
                    .MapEnum<FarmBoundarySource>("farm_boundary_source", "system", translator)
                    .MapEnum<BoundaryExceptionState>("boundary_exception_state", "system", translator)
                    .MapEnum<BoundaryExceptionDecision>("boundary_exception_decision", "system", translator)
                    .MapEnum<BoundaryExceptionSource>("boundary_exception_source", "system", translator)
                    .MapEnum<AuditActorType>("audit_actor_type", "system", translator)));

        services.AddScoped<IFarmUnitOfWork>(serviceProvider =>
            serviceProvider.GetRequiredService<FarmsDbContext>());
        services.AddScoped<IFarmRepository, FarmRepository>();
        services.AddScoped<IMappingCandidateReviewRepository, MappingCandidateReviewRepository>();
        services.AddScoped<IPublishedMapPlantEdits, PublishedMapPlantEdits>();
        services.AddScoped<FarmBaseMapReadAccess>();
        services.AddScoped<IFarmBaseMapQueries, FarmBaseMapQueries>();
        services.AddScoped<IFarmBaseMapDetailQueries, FarmBaseMapDetailQueries>();
        services.AddScoped<IFarmBaseMapComparisonQueries, FarmBaseMapComparisonQueries>();
        services.AddScoped<IFarmBaseMapPlantQueries, FarmBaseMapPlantQueries>();
        services.AddScoped<IFarmBoundaryRepository, FarmBoundaryRepository>();
        services.AddScoped<IBoundaryExceptionRepository, BoundaryExceptionRepository>();
        services.AddScoped<IFarmQueries, FarmQueries>();
        services.AddScoped<IFarmZoneRepository, FarmZoneRepository>();
        services.AddScoped<IFarmZoneQueries, FarmZoneQueries>();
        services.AddScoped<
            IFarmArchiveDependencyQuery,
            LegacyReadOnlyFarmArchiveDependencyQuery>();
        services.AddScoped<IMissionPlanningReferenceQuery, MissionPlanningReferenceQuery>();
        services.AddScoped<IFarmAssignmentReferenceQuery, FarmAssignmentReferenceQuery>();
        services.AddScoped<
            ISurveyRequestFarmReferenceQuery,
            SurveyRequestFarmReferenceQuery>();
        services.AddScoped<IFarmGeometryPolicy, FarmGeometryPolicy>();
        services.AddScoped<IFarmBoundaryPolicy, FarmBoundaryPolicy>();
        services.AddScoped<IFarmProvisioningPort, FarmProvisioningPort>();
        services.AddScoped<IFarmBaseMapPublicationService, FarmBaseMapPublicationService>();
        services.AddScoped<IFarmOperationalContextQueries, FarmOperationalContextQueries>();
        services.AddScoped<IBaselineMappingBatchValidator, BaselineMappingBatchValidator>();
        services.AddScoped<IFarmZonePlantMembershipService, FarmZonePlantMembershipService>();

        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(mediatR =>
            mediatR.RegisterServicesFromAssembly(assembly));
        services.AddValidatorsFromAssembly(
            assembly,
            includeInternalTypes: true);

        return services;
    }
}
