using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class FieldCheckinPolicyConfiguration
    : IEntityTypeConfiguration<FieldCheckinPolicy>
{
    public void Configure(EntityTypeBuilder<FieldCheckinPolicy> builder)
    {
        builder.ToTable(
            "field_checkin_policies",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_field_checkin_policies_window",
                    "effective_to IS NULL OR effective_to > effective_from");
                table.HasCheckConstraint(
                    "ck_field_checkin_policies_version",
                    "version_number >= 1");
                table.HasCheckConstraint(
                    "ck_field_checkin_policies_bounds",
                    "challenge_ttl_seconds BETWEEN 60 AND 1800 AND " +
                    "challenge_reuse_min_remaining_seconds >= 0 AND challenge_reuse_min_remaining_seconds <= challenge_ttl_seconds AND " +
                    "max_capture_age_seconds BETWEEN 30 AND 1800 AND " +
                    "max_future_skew_seconds BETWEEN 0 AND 300 AND " +
                    "max_gps_accuracy_meters >= 5 AND max_gps_accuracy_meters <= 1000 AND " +
                    "farm_buffer_meters >= 10 AND farm_buffer_meters <= 5000 AND " +
                    "max_evidences_per_stage_per_attempt BETWEEN 1 AND 20 AND " +
                    "max_file_size_bytes BETWEEN 524288 AND 10485760");
            });

        builder.HasKey(x => x.Id).HasName("pk_field_checkin_policies");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.VersionNumber).HasColumnName("version_number").HasColumnType("integer").IsRequired();
        builder.Property(x => x.PredecessorVersionId).HasColumnName("predecessor_version_id").HasColumnType("uuid");
        builder.Property(x => x.RequireForStartFlight).HasColumnName("require_for_start_flight").HasColumnType("boolean").IsRequired();
        builder.Property(x => x.ChallengeTtlSeconds).HasColumnName("challenge_ttl_seconds").HasColumnType("integer").IsRequired();
        builder.Property(x => x.ChallengeReuseMinRemainingSeconds).HasColumnName("challenge_reuse_min_remaining_seconds").HasColumnType("integer").IsRequired();
        builder.Property(x => x.EnforceCapturedAfterChallenge).HasColumnName("enforce_captured_after_challenge").HasColumnType("boolean").IsRequired();
        builder.Property(x => x.MaxCaptureAgeSeconds).HasColumnName("max_capture_age_seconds").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MaxFutureSkewSeconds).HasColumnName("max_future_skew_seconds").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MaxGpsAccuracyMeters).HasColumnName("max_gps_accuracy_meters").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.FarmBufferMeters).HasColumnName("farm_buffer_meters").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.OutOfRangeMode).HasColumnName("out_of_range_mode").HasColumnType("system.field_checkin_out_of_range_mode").HasSentinel((FieldCheckinOutOfRangeMode)(-1)).IsRequired();
        builder.Property(x => x.MaxEvidencesPerStagePerAttempt).HasColumnName("max_evidences_per_stage_per_attempt").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MaxFileSizeBytes).HasColumnName("max_file_size_bytes").HasColumnType("integer").IsRequired();
        builder.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasColumnType("character varying(100)").HasMaxLength(100).IsRequired();
        builder.Property(x => x.EvidenceReference).HasColumnName("evidence_reference").HasColumnType("character varying(500)").HasMaxLength(500);

        builder.HasIndex(x => x.VersionNumber)
            .HasDatabaseName("uq_field_checkin_policies_version")
            .IsUnique();

        builder.HasIndex(x => x.EffectiveFrom)
            .HasDatabaseName("ix_field_checkin_policies_effective")
            .IsDescending(true);

        builder.HasIndex(x => x.EffectiveTo)
            .HasDatabaseName("uq_field_checkin_policies_one_active")
            .HasFilter("effective_to IS NULL")
            .IsUnique()
            .AreNullsDistinct(false);

        builder.HasOne<FieldCheckinPolicy>()
            .WithMany()
            .HasForeignKey(x => x.PredecessorVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_policies_predecessor");
    }
}
