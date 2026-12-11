using System.Data.Common;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;
using AgriDrone.SharedInfrastructure.Messaging.Outbox;
using AgriDrone.SharedInfrastructure.Messaging.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Notifications;

internal sealed class QualityRefundEmailOutboxWriter(
    DbContextOptions<AgriDroneSchemaDbContext> options,
    OutboxMessageFactory outboxFactory) : IQualityRefundEmailOutboxWriter
{
    public async Task EnqueueAsync(
        DbTransaction transaction,
        EmailNotificationRequestedV1 payload,
        Guid tenantId,
        Guid? actorId,
        Guid? correlationId,
        DateTimeOffset occurredAt,
        string partitionKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(payload);

        await using var db = new AgriDroneSchemaDbContext(options);
        db.Database.SetDbConnection(transaction.Connection!);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);

        var resolvedCorrelationId = correlationId is { } c && c != Guid.Empty
            ? c
            : Guid.CreateVersion7();
        var resolvedActorId = actorId is { } a && a != Guid.Empty ? a : (Guid?)null;
        var resolvedTenantId = tenantId != Guid.Empty ? tenantId : (Guid?)null;

        var envelope = IntegrationEventEnvelopeFactory.Create(
            IntegrationEventDescriptors.EmailNotificationRequestedV1,
            messageId: payload.NotificationId,
            correlationId: resolvedCorrelationId,
            tenantId: resolvedTenantId,
            actorId: resolvedActorId,
            occurredAt: occurredAt,
            payload: payload);

        db.Set<OutboxMessage>().Add(outboxFactory.Create(
            envelope,
            IntegrationEventTypes.EmailNotificationRequestedV1,
            partitionKey));

        await db.SaveChangesAsync(cancellationToken);
    }
}
