using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class CaptureFieldCheckinChallengeConfiguration
    : IEntityTypeConfiguration<CaptureFieldCheckinChallenge>
{
    public void Configure(EntityTypeBuilder<CaptureFieldCheckinChallenge> builder)
    {
        builder.ToTable(
            "capture_field_checkin_challenges",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_field_checkin_challenges_window",
                    "expires_at > issued_at");
            });

        builder.HasKey(x => x.Id).HasName("pk_capture_field_checkin_challenges");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.PolicyVersionId).HasColumnName("policy_version_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SurveyOrderId).HasColumnName("survey_order_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CaptureAttemptId).HasColumnName("capture_attempt_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.SystemManagerProfileId).HasColumnName("system_manager_profile_id").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.Nonce).HasColumnName("nonce").HasColumnType("character varying(64)").HasMaxLength(64).IsRequired();
        builder.Property(x => x.IssuedAt).HasColumnName("issued_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ConsumedAt).HasColumnName("consumed_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ConsumedEvidenceId).HasColumnName("consumed_evidence_id").HasColumnType("uuid");

        builder.HasIndex(x => x.Nonce)
            .HasDatabaseName("uq_field_checkin_challenges_nonce")
            .IsUnique();

        builder.HasIndex(x => new { x.CaptureAttemptId, x.SystemManagerProfileId, x.ExpiresAt })
            .HasDatabaseName("ix_field_checkin_challenges_attempt")
            .IsDescending(false, false, true);

        builder.HasOne<FieldCheckinPolicy>()
            .WithMany()
            .HasForeignKey(x => x.PolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_challenges_policy");

        builder.HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(x => x.SurveyOrderId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_challenges_order");

        builder.HasOne<CaptureAttempt>()
            .WithMany()
            .HasForeignKey(x => x.CaptureAttemptId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_challenges_attempt");
    }
}
