using AgriDrone.Modules.Notifications.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Notifications.Infrastructure.Persistence.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable(
            "notifications",
            "notification",
            tableBuilder =>
            {
                tableBuilder.HasComment(
                    "In-app notifications such as severe disease, task assignment, or processing completion.");
                tableBuilder.HasCheckConstraint(
                    "ck_notification_read_time",
                    "(is_read = FALSE AND read_at IS NULL) OR " +
                    "(is_read = TRUE AND read_at IS NOT NULL)");
                tableBuilder.HasCheckConstraint(
                    "ck_notification_farm_tenant_context",
                    "farm_id IS NULL OR tenant_id IS NOT NULL");
                tableBuilder.HasCheckConstraint(
                    "ck_notification_quality_refund_context",
                    "entity_type IS DISTINCT FROM 'QualityRefundCase' OR " +
                    "(tenant_id IS NOT NULL AND farm_id IS NOT NULL AND entity_id IS NOT NULL)");
                tableBuilder.HasCheckConstraint("ck_notification_survey_lifecycle_context", LifecycleContext);
            });

        builder.HasKey(notification => notification.Id).HasName("pk_notifications");
        builder.Property(n => n.SourcePublicationId).HasColumnName("source_publication_id");
        builder.Property(n => n.LifecycleEventKey).HasColumnName("lifecycle_event_key").HasMaxLength(150);
        builder.Property(n => n.LifecycleAudience).HasColumnName("lifecycle_audience").HasMaxLength(7);
        builder.HasIndex(n => new { n.LifecycleEventKey, n.UserId }).IsUnique()
            .HasDatabaseName("uq_notifications_lifecycle_event_recipient").HasFilter("lifecycle_event_key IS NOT NULL");
        builder.ToTable("notifications", "notification", t => t.HasCheckConstraint("ck_notification_health_publication",
            "source_publication_id IS NULL OR (notification_type = 'PLANT_HEALTH_PUBLISHED' AND tenant_id IS NOT NULL AND farm_id IS NOT NULL AND entity_type IS NOT NULL AND entity_type = 'PlantHealthPublication' AND entity_id IS NOT NULL AND entity_id = source_publication_id)"));
        builder.HasIndex(n => n.SourcePublicationId).IsUnique().HasFilter("source_publication_id IS NOT NULL")
            .HasDatabaseName("uq_notification_health_publication");

        builder.Property(notification => notification.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .HasDefaultValueSql("gen_random_uuid()")
            .ValueGeneratedOnAdd();

        builder.Property(notification => notification.UserId)
            .HasColumnName("user_id")
            .HasColumnType("uuid");

        builder.Property(notification => notification.TenantId)
            .HasColumnName("tenant_id")
            .HasColumnType("uuid");

        builder.Property(notification => notification.FarmId)
            .HasColumnName("farm_id")
            .HasColumnType("uuid");

        builder.Property(notification => notification.NotificationType)
            .HasColumnName("notification_type")
            .HasColumnType("character varying(50)")
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(notification => notification.Title)
            .HasColumnName("title")
            .HasColumnType("character varying(200)")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(notification => notification.Message)
            .HasColumnName("message")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(notification => notification.EntityType)
            .HasColumnName("entity_type")
            .HasColumnType("character varying(50)")
            .HasMaxLength(50);

        builder.Property(notification => notification.EntityId)
            .HasColumnName("entity_id")
            .HasColumnType("uuid");

        builder.Property(notification => notification.IsRead)
            .HasColumnName("is_read")
            .HasColumnType("boolean")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(notification => notification.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("NOW()")
            .IsRequired();

        builder.Property(notification => notification.ReadAt)
            .HasColumnName("read_at")
            .HasColumnType("timestamp with time zone");

        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt })
            .HasDatabaseName("ix_notifications_user_unread")
            .HasFilter("is_read = FALSE")
            .IsDescending(false, true);

        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt, notification.Id })
            .HasDatabaseName("ix_notifications_user_created_id")
            .IsDescending(false, true, true);

        builder.HasIndex(notification => new { notification.NotificationType, notification.EntityId, notification.UserId })
            .HasDatabaseName("uq_notifications_quality_refund_event_recipient")
            .IsUnique()
            .HasFilter("entity_type = 'QualityRefundCase'");

        builder.HasIndex(notification => new { notification.TenantId, notification.CreatedAt })
            .HasDatabaseName("ix_notifications_tenant_created")
            .IsDescending(false, true);

        builder.HasIndex(notification => new { notification.FarmId, notification.CreatedAt })
            .HasDatabaseName("ix_notifications_farm_created")
            .IsDescending(false, true);
    }

    private const string LifecycleContext = "(lifecycle_event_key IS NULL AND lifecycle_audience IS NULL) OR " +
        "(lifecycle_event_key IS NOT NULL AND lifecycle_audience IS NOT NULL AND entity_type IS NOT NULL " +
        "AND entity_id IS NOT NULL AND ((lifecycle_audience = 'ADMIN' AND entity_type = 'SurveyRequest') OR " +
        "(lifecycle_audience = 'OWNER' AND entity_type = 'SurveyRequest' AND tenant_id IS NOT NULL) OR " +
        "(lifecycle_audience IN ('OWNER','MANAGER','ADMIN') AND entity_type = 'SurveyOrder' " +
        "AND tenant_id IS NOT NULL AND farm_id IS NOT NULL)))";
}
