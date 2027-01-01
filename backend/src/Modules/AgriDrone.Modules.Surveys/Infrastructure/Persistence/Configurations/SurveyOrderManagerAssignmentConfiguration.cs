using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class SurveyOrderManagerAssignmentConfiguration
    : IEntityTypeConfiguration<SurveyOrderManagerAssignment>
{
    public void Configure(EntityTypeBuilder<SurveyOrderManagerAssignment> builder)
    {
        builder.ToTable(
            "survey_order_manager_assignments",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_order_mgr_assignments_deadline_all_or_none",
                    "(flight_deadline_policy_version_id IS NULL AND flight_deadline_days IS NULL AND deadline_time_zone_id IS NULL AND flight_deadline_start_at IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL) OR (flight_deadline_policy_version_id IS NOT NULL AND flight_deadline_days IS NOT NULL AND flight_deadline_days BETWEEN 1 AND 180 AND deadline_time_zone_id IS NOT NULL AND ((flight_deadline_start_at IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL) OR ((flight_deadline_start_at IS NOT NULL OR status NOT IN ('ASSIGNED', 'ACCEPTED')) AND initial_flight_deadline_at IS NOT NULL AND current_flight_deadline_at >= initial_flight_deadline_at AND current_flight_deadline_at IS NOT NULL AND deadline_local_date IS NOT NULL)))");
            });

        builder.HasKey(x => x.Id)
            .HasName("pk_survey_order_manager_assignments");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.SurveyOrderId)
            .HasColumnName("survey_order_id")
            .IsRequired();

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.FarmId)
            .HasColumnName("farm_id")
            .IsRequired();

        builder.Property(x => x.SystemManagerProfileId)
            .HasColumnName("system_manager_profile_id")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasColumnType("system.survey_order_manager_assignment_status")
            .HasSentinel((SurveyOrderManagerAssignmentStatus)(-1))
            .IsRequired();

        builder.Property(x => x.AssignedBy)
            .HasColumnName("assigned_by")
            .IsRequired();

        builder.Property(x => x.AssignedAt)
            .HasColumnName("assigned_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.AssignmentReason)
            .HasColumnName("assignment_reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .IsRequired();

        builder.Property(x => x.AcceptedAt)
            .HasColumnName("accepted_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.AcceptOperationId)
            .HasColumnName("accept_operation_id");

        builder.Property(x => x.AcceptNote)
            .HasColumnName("accept_note")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500);

        builder.Property(x => x.RejectedAt)
            .HasColumnName("rejected_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.RejectOperationId)
            .HasColumnName("reject_operation_id");

        builder.Property(x => x.RejectionReason)
            .HasColumnName("rejection_reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500);

        builder.Property(x => x.CheckedOutAt)
            .HasColumnName("checked_out_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.CheckoutOperationId)
            .HasColumnName("checkout_operation_id");

        builder.Property(x => x.CheckoutNote)
            .HasColumnName("checkout_note")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500);

        builder.Property(x => x.ReleasedAt)
            .HasColumnName("released_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.ReleaseReason)
            .HasColumnName("release_reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500);

        builder.Property(x => x.FlightDeadlinePolicyVersionId)
            .HasColumnName("flight_deadline_policy_version_id")
            .HasColumnType("uuid");

        builder.Property(x => x.FlightDeadlineDays)
            .HasColumnName("flight_deadline_days")
            .HasColumnType("integer");

        builder.Property(x => x.FlightDeadlineStartAt)
            .HasColumnName("flight_deadline_start_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.InitialFlightDeadlineAt)
            .HasColumnName("initial_flight_deadline_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.CurrentFlightDeadlineAt)
            .HasColumnName("current_flight_deadline_at")
            .HasColumnType("timestamp with time zone");

        builder.Property(x => x.DeadlineLocalDate)
            .HasColumnName("deadline_local_date")
            .HasColumnType("date");

        builder.Property(x => x.DeadlineTimeZoneId)
            .HasColumnName("deadline_time_zone_id")
            .HasColumnType("character varying(100)")
            .HasMaxLength(100);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired();

        builder.HasIndex(x => x.SurveyOrderId)
            .HasDatabaseName("uq_order_mgr_assignments_one_active_per_order")
            .HasFilter("status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)")
            .IsUnique();

        builder.HasIndex(x => x.SystemManagerProfileId)
            .HasDatabaseName("uq_order_mgr_assignments_one_active_per_manager")
            .HasFilter("status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)")
            .IsUnique();

        builder.HasIndex(x => new { x.SurveyOrderId, x.OperationId })
            .HasDatabaseName("uq_order_mgr_assignments_operation")
            .IsUnique();

        builder.HasIndex(x => new { x.SystemManagerProfileId, x.Status })
            .HasDatabaseName("ix_order_mgr_assignments_profile_status");

        builder.HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(x => x.SurveyOrderId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_survey_order");

        builder.HasOne<ManagerFlightDeadlinePolicy>()
            .WithMany()
            .HasForeignKey(x => x.FlightDeadlinePolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_deadline_policy");
    }
}
