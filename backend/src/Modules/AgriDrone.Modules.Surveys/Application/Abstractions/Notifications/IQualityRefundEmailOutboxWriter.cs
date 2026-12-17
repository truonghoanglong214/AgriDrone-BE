using System.Data.Common;
using AgriDrone.IntegrationContracts.Notifications;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;

public interface IQualityRefundEmailOutboxWriter
{
    Task EnqueueAsync(
        DbTransaction transaction,
        EmailNotificationRequestedV1 payload,
        Guid tenantId,
        Guid? actorId,
        Guid? correlationId,
        DateTimeOffset occurredAt,
        string partitionKey,
        CancellationToken cancellationToken = default);
}
