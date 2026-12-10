using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class ManagerFlightDeadlineOverrunConfiguration
    : IEntityTypeConfiguration<ManagerFlightDeadlineOverrun>
{
    public void Configure(EntityTypeBuilder<ManagerFlightDeadlineOverrun> builder)
    {
        builder.ToTable(
            "manager_flight_deadline_overruns",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_mgr_deadline_overruns_overdue_nonnegative",
                    "overdue_duration_minutes >= 0");
                table.HasCheckConstraint(
                    "ck_mgr_deadline_overruns_extension_days",
                    "(requested_extension_days IS NULL OR requested_extension_days BETWEEN 1 AND 90) AND (approved_extension_days IS NULL OR approved_extension_days BETWEEN 1 AND 180)");
            });

        builder.HasKey(x => x.Id).HasName("pk_manager_flight_deadline_overruns");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.AssignmentId).HasColumnName("assignment_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SurveyOrderId).HasColumnName("survey_order_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.FarmId).HasColumnName("farm_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SystemManagerProfileId).HasColumnName("system_manager_profile_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("system.manager_deadline_overrun_kind").HasSentinel((ManagerDeadlineOverrunKind)(-1)).IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasColumnType("character varying(64)").HasMaxLength(64).IsRequired();
        builder.Property(x => x.ReasonDescription).HasColumnName("reason_description").HasColumnType("character varying(1000)").HasMaxLength(1000).IsRequired();
        builder.Property(x => x.EvidenceReference).HasColumnName("evidence_reference").HasColumnType("character varying(500)").HasMaxLength(500).IsRequired();
        builder.Property(x => x.EvidenceSummary).HasColumnName("evidence_summary").HasColumnType("character varying(300)").HasMaxLength(300).IsRequired();
        builder.Property(x => x.OverdueDurationMinutes).HasColumnName("overdue_duration_minutes").HasColumnType("integer").IsRequired();
        builder.Property(x => x.DeadlineAtSubmissionUtc).HasColumnName("deadline_at_submission_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.RequestedExtensionDays).HasColumnName("requested_extension_days").HasColumnType("integer");
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SubmittedBy).HasColumnName("submitted_by").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SubmittedAt).HasColumnName("submitted_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ReviewStatus).HasColumnName("review_status").HasColumnType("system.manager_deadline_overrun_review_status").HasSentinel((ManagerDeadlineOverrunReviewStatus)(-1)).IsRequired();
        builder.Property(x => x.ReviewedBy).HasColumnName("reviewed_by").HasColumnType("uuid");
        builder.Property(x => x.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ReviewNote).HasColumnName("review_note").HasColumnType("character varying(500)").HasMaxLength(500);
        builder.Property(x => x.ApprovedExtensionDays).HasColumnName("approved_extension_days").HasColumnType("integer");
        builder.Property(x => x.NewFlightDeadlineAt).HasColumnName("new_flight_deadline_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.AssignmentId, x.OperationId })
            .HasDatabaseName("uq_mgr_deadline_overruns_operation")
            .IsUnique();

        builder.HasIndex(x => new { x.SurveyOrderId, x.ReviewStatus })
            .HasDatabaseName("ix_mgr_deadline_overruns_order_status");

        builder.HasIndex(x => new { x.AssignmentId, x.ReviewStatus })
            .HasDatabaseName("ix_mgr_deadline_overruns_assignment_status");

        builder.HasOne<SurveyOrderManagerAssignment>()
            .WithMany()
            .HasForeignKey(x => x.AssignmentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_assignment");

        builder.HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(x => x.SurveyOrderId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_order");
    }
}
