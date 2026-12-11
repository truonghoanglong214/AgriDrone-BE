using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Notifications.Application.EmailTemplates;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.Modules.Notifications.Infrastructure.Messaging;
using AgriDrone.Modules.Notifications.Infrastructure.Persistence;
using AgriDrone.SharedInfrastructure.Messaging;
using AgriDrone.SharedInfrastructure.Messaging.Consumers;
using AgriDrone.SharedInfrastructure.Persistence;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgriDrone.Modules.Notifications;

public static class DependencyInjection
{
    public static IServiceCollection AddNotificationsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetRequiredAgriDroneConnectionString();

        services.AddDbContext<NotificationsDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.AddScoped<WebNotificationInbox>();
        services.AddScoped<IEmailTemplate, TenantInvitationEmailTemplate>();
        services.AddScoped<IEmailTemplate, TenantWelcomeEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyRequestAcknowledgementEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyRequestRejectedEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyRequestApprovedEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyAppointmentProposedEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyAppointmentUpdatedEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyDepositPaidEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyInvoicePaymentDueEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyOrderCancelledEmailTemplate>();
        services.AddScoped<IEmailTemplate, SurveyCancellationRefundedEmailTemplate>();
        services.AddScoped<IEmailTemplate, QualityRefundDecidedEmailTemplate>();
        services.AddScoped<IEmailTemplate, QualityRefundTransferredEmailTemplate>();
        services.AddScoped<IEmailTemplate, V3SurveyResultReleasedEmailTemplate>();
        services.AddScoped<EmailTemplateRenderer>();
        services.AddScoped<
            IIntegrationMessageHandler<EmailNotificationRequestedV1>,
            EmailNotificationRequestedHandler>();
        services.AddIntegrationConsumer<EmailNotificationRequestedProcessor>(
            IntegrationConsumerNames.NotificationsEmailV1);

        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(mediatR =>
            mediatR.RegisterServicesFromAssembly(assembly));
        services.AddValidatorsFromAssembly(
            assembly,
            includeInternalTypes: true);

        return services;
    }
}
