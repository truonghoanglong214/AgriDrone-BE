using System.Data.Common;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Database.Notifications;

internal sealed class QualityRefundNotificationWriter(
    DbContextOptions<AgriDroneSchemaDbContext> options, ILogger<QualityRefundNotificationWriter> logger)
    : IQualityRefundNotificationWriter
{
    public async Task WriteAsync(
        DbTransaction transaction, QualityRefundCase refundCase, QualityRefundNotificationEvent notificationEvent,
        DateTimeOffset occurredAt, CancellationToken cancellationToken)
    {
        await using var db = new AgriDroneSchemaDbContext(options);
        db.Database.SetDbConnection(transaction.Connection!);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);

        var recipients = await ResolveRecipients(db, refundCase, notificationEvent).ToListAsync(cancellationToken);
        if (recipients.Count == 0)
        {
            logger.LogWarning("No recipient for quality refund notification {Event} on case {CaseId}.",
                notificationEvent, refundCase.Id);
            return;
        }

        var (type, title, message) = Describe(notificationEvent, refundCase.Status);
        foreach (var recipient in recipients)
        {
            var notification = Notification.ForQualityRefund(
                recipient, refundCase.TenantId, refundCase.FarmId, refundCase.Id, type, title, message, occurredAt);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO notification.notifications
                    (id, user_id, tenant_id, farm_id, notification_type, title, message, entity_type, entity_id, created_at)
                VALUES ({notification.Id}, {notification.UserId}, {notification.TenantId}, {notification.FarmId},
                    {notification.NotificationType}, {notification.Title}, {notification.Message},
                    {notification.EntityType}, {notification.EntityId}, {notification.CreatedAt})
                ON CONFLICT (notification_type, entity_id, user_id) WHERE entity_type = 'QualityRefundCase'
                DO NOTHING
                """, cancellationToken);
        }
    }

    private static IQueryable<Guid> ResolveRecipients(
        AgriDroneSchemaDbContext db, QualityRefundCase refundCase, QualityRefundNotificationEvent notificationEvent) =>
        notificationEvent switch
        {
            QualityRefundNotificationEvent.Submitted => WebNotificationRecipients.CurrentOrderManagers(db)
                .Where(manager => manager.OrderId == refundCase.SurveyOrderId && manager.TenantId == refundCase.TenantId &&
                    manager.FarmId == refundCase.FarmId)
                .Select(manager => manager.UserId),
            QualityRefundNotificationEvent.Verified => WebNotificationRecipients.ActiveUsersWithRole(db, SystemRoleCodes.SystemAdmin),
            _ => db.Set<User>().AsNoTracking().Where(user => user.Id == refundCase.ReportedBy).Select(user => user.Id)
        };

    private static (string Type, string Title, string Message) Describe(
        QualityRefundNotificationEvent notificationEvent, QualityRefundStatus status) => notificationEvent switch
        {
            QualityRefundNotificationEvent.Submitted => (Notification.QualityRefundSubmitted,
                "Có khiếu nại kết quả khảo sát mới", "Mở hồ sơ để xác minh các trụ được báo sai."),
            QualityRefundNotificationEvent.Verified => (Notification.QualityRefundVerified,
                "Khiếu nại đã được xác minh", "Mở hồ sơ để xem kết quả xác minh và quyết định hoàn tiền."),
            QualityRefundNotificationEvent.Decided when status == QualityRefundStatus.Approved => (Notification.QualityRefundDecided,
                "Yêu cầu hoàn tiền đã được duyệt", "Mở hồ sơ để theo dõi trạng thái hoàn tiền."),
            QualityRefundNotificationEvent.Decided => (Notification.QualityRefundDecided,
                "Yêu cầu hoàn tiền bị từ chối", "Mở hồ sơ để xem quyết định."),
            QualityRefundNotificationEvent.Transferred => (Notification.QualityRefundTransferred,
                "Đã ghi nhận chuyển khoản hoàn tiền", "Mở hồ sơ để xem biên lai hoàn tiền."),
            _ => throw new ArgumentOutOfRangeException(nameof(notificationEvent))
        };
}
