using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class CaptureFieldEvidenceConfiguration
    : IEntityTypeConfiguration<CaptureFieldEvidence>
{
    public void Configure(EntityTypeBuilder<CaptureFieldEvidence> builder)
    {
        builder.ToTable(
            "capture_field_evidences",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_coordinates",
                    "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180");
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_file_size",
                    "file_size_bytes > 0 AND file_size_bytes <= 10485760");
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_metrics",
                    "horizontal_accuracy_meters >= 0 AND distance_to_farm_meters >= 0 AND allowed_radius_meters > 0");
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_platform",
                    "client_platform IN ('ANDROID', 'IOS')");
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_distance_source",
                    "distance_reference_source IN ('APPROVED_BOUNDARY', 'FARM_POLYGON', 'FARM_CENTER_AREA')");
                table.HasCheckConstraint(
                    "ck_capture_field_evidences_preflight_challenge",
                    "stage <> 'PRE_FLIGHT_CHECKIN'::system.capture_field_evidence_stage OR challenge_id IS NOT NULL");
            });

        builder.HasKey(x => x.Id).HasName("pk_capture_field_evidences");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.PolicyVersionId).HasColumnName("policy_version_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SurveyOrderId).HasColumnName("survey_order_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CaptureAttemptId).HasColumnName("capture_attempt_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.FarmId).HasColumnName("farm_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SystemManagerProfileId).HasColumnName("system_manager_profile_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.Stage).HasColumnName("stage").HasColumnType("system.capture_field_evidence_stage").HasSentinel((CaptureFieldEvidenceStage)(-1)).IsRequired();
        builder.Property(x => x.ChallengeId).HasColumnName("challenge_id").HasColumnType("uuid");
        builder.Property(x => x.MinioObjectKey).HasColumnName("minio_object_key").HasColumnType("character varying(500)").HasMaxLength(500).IsRequired();
        builder.Property(x => x.ContentType).HasColumnName("content_type").HasColumnType("character varying(50)").HasMaxLength(50).IsRequired();
        builder.Property(x => x.FileSizeBytes).HasColumnName("file_size_bytes").HasColumnType("bigint").IsRequired();
        builder.Property(x => x.Sha256).HasColumnName("sha256").HasColumnType("character varying(64)").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Latitude).HasColumnName("latitude").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.Longitude).HasColumnName("longitude").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.Location).HasColumnName("location").HasColumnType("geography(Point,4326)").IsRequired();
        builder.Property(x => x.HorizontalAccuracyMeters).HasColumnName("horizontal_accuracy_meters").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.DistanceToFarmMeters).HasColumnName("distance_to_farm_meters").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.AllowedRadiusMeters).HasColumnName("allowed_radius_meters").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.DistanceReferenceSource).HasColumnName("distance_reference_source").HasColumnType("character varying(32)").HasMaxLength(32).IsRequired();
        builder.Property(x => x.IsMockLocationDetected).HasColumnName("is_mock_location_detected").HasColumnType("boolean").IsRequired();
        builder.Property(x => x.DeviceCapturedAt).HasColumnName("device_captured_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ExifCapturedAt).HasColumnName("exif_captured_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ServerReceivedAt).HasColumnName("server_received_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ClientPlatform).HasColumnName("client_platform").HasColumnType("character varying(20)").HasMaxLength(20).IsRequired();
        builder.Property(x => x.DeviceModel).HasColumnName("device_model").HasColumnType("character varying(120)").HasMaxLength(120);
        builder.Property(x => x.Note).HasColumnName("note").HasColumnType("character varying(500)").HasMaxLength(500);
        builder.Property(x => x.VerificationStatus).HasColumnName("verification_status").HasColumnType("system.capture_field_evidence_verification_status").HasSentinel((CaptureFieldEvidenceVerificationStatus)(-1)).IsRequired();
        builder.Property(x => x.VerificationNote).HasColumnName("verification_note").HasColumnType("character varying(500)").HasMaxLength(500);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SubmittedBy).HasColumnName("submitted_by").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(x => new { x.CaptureAttemptId, x.OperationId })
            .HasDatabaseName("uq_capture_field_evidences_operation")
            .IsUnique();

        builder.HasIndex(x => new { x.CaptureAttemptId, x.Stage, x.CreatedAt })
            .HasDatabaseName("ix_capture_field_evidences_attempt_stage")
            .IsDescending(false, false, true);

        builder.HasIndex(x => new { x.SurveyOrderId, x.CreatedAt })
            .HasDatabaseName("ix_capture_field_evidences_order")
            .IsDescending(false, true);

        builder.HasOne<FieldCheckinPolicy>()
            .WithMany()
            .HasForeignKey(x => x.PolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_policy");

        builder.HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(x => x.SurveyOrderId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_order");

        builder.HasOne<CaptureAttempt>()
            .WithMany()
            .HasForeignKey(x => x.CaptureAttemptId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_attempt");

        builder.HasOne<CaptureFieldCheckinChallenge>()
            .WithMany()
            .HasForeignKey(x => x.ChallengeId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_challenge");
    }
}
