using System.Data.Common;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Payments;

public interface IQualityRefundNotificationWriter
{
    Task WriteAsync(
        DbTransaction transaction, QualityRefundCase refundCase, QualityRefundNotificationEvent notificationEvent,
        DateTimeOffset occurredAt, CancellationToken cancellationToken);
}

public enum QualityRefundNotificationEvent
{
    Submitted,
    Verified,
    Decided,
    Transferred
}
