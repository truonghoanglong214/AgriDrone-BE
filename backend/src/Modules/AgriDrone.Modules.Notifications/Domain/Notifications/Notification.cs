using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Notifications.Domain.Notifications;

public sealed class Notification : Entity
{
    public const string SurveyV3Released = "SURVEY_V3_RELEASED";
    public const string SurveyOrderEntityType = "SurveyOrder";
    public const string SurveyRequestEntityType = "SurveyRequest";
    public const string OwnerAudience = "OWNER";
    public const string ManagerAudience = "MANAGER";
    public const string AdminAudience = "ADMIN";
    public const string QualityRefundEntityType = "QualityRefundCase";
    public const string QualityRefundSubmitted = "QUALITY_REFUND_SUBMITTED";
    public const string QualityRefundVerified = "QUALITY_REFUND_VERIFIED";
    public const string QualityRefundDecided = "QUALITY_REFUND_DECIDED";
    public const string QualityRefundTransferred = "QUALITY_REFUND_TRANSFERRED";

    private Notification()
    {
    }

    public Guid UserId { get; private set; }

    public Guid? TenantId { get; private set; }

    public Guid? FarmId { get; private set; }

    public string NotificationType { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    public string Message { get; private set; } = null!;

    public string? EntityType { get; private set; }

    public Guid? EntityId { get; private set; }

    public bool IsRead { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReadAt { get; private set; }

    public Guid? SourcePublicationId { get; private set; }

    public string? LifecycleEventKey { get; private set; }

    public string? LifecycleAudience { get; private set; }

    public static Notification ForV3SurveyRelease(
        Guid ownerId, Guid tenantId, Guid farmId, Guid orderId, DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(ownerId);
        DomainGuard.NotEmpty(tenantId);
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(orderId);
        DomainGuard.Utc(createdAt);
        return new Notification
        {
            Id = Guid.CreateVersion7(),
            UserId = ownerId,
            TenantId = tenantId,
            FarmId = farmId,
            NotificationType = SurveyV3Released,
            Title = "Kết quả khảo sát đã được mở",
            Message = "Bạn có thể xem kết quả khảo sát và thời hạn khiếu nại trong chi tiết đơn.",
            EntityType = SurveyOrderEntityType,
            EntityId = orderId,
            CreatedAt = createdAt
        };
    }

    public static Notification ForQualityRefund(
        Guid userId, Guid tenantId, Guid farmId, Guid caseId,
        string notificationType, string title, string message, DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(userId);
        DomainGuard.NotEmpty(tenantId);
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(caseId);
        DomainGuard.Utc(createdAt);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (notificationType is not (QualityRefundSubmitted or QualityRefundVerified or
            QualityRefundDecided or QualityRefundTransferred))
        {
            throw new ArgumentOutOfRangeException(nameof(notificationType));
        }

        return new Notification
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TenantId = tenantId,
            FarmId = farmId,
            NotificationType = notificationType,
            Title = title,
            Message = message,
            EntityType = QualityRefundEntityType,
            EntityId = caseId,
            CreatedAt = createdAt
        };
    }

    public static Notification ForPublishedPlantHealth(Guid ownerId, Guid tenantId, Guid farmId, Guid publicationId,
        string teamLabelLimitation, DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(ownerId); DomainGuard.NotEmpty(tenantId); DomainGuard.NotEmpty(farmId); DomainGuard.NotEmpty(publicationId);
        DomainGuard.Utc(createdAt); ArgumentException.ThrowIfNullOrWhiteSpace(teamLabelLimitation);
        return new()
        {
            Id = Guid.CreateVersion7(), UserId = ownerId, TenantId = tenantId, FarmId = farmId,
            NotificationType = "PLANT_HEALTH_PUBLISHED", Title = "Đã công bố kết quả khảo sát sơ bộ",
            Message = $"Kết quả sức khỏe cây trồng đã được duyệt và công bố. Đây là kết quả nghi ngờ sơ bộ, không phải chẩn đoán. {teamLabelLimitation}",
            EntityType = "PlantHealthPublication", EntityId = publicationId, SourcePublicationId = publicationId, CreatedAt = createdAt
        };
    }
}
