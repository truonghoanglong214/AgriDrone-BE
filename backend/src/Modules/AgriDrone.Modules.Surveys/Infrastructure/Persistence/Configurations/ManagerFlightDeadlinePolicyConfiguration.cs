using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class ManagerFlightDeadlinePolicyConfiguration
    : IEntityTypeConfiguration<ManagerFlightDeadlinePolicy>
{
    public void Configure(EntityTypeBuilder<ManagerFlightDeadlinePolicy> builder)
    {
        builder.ToTable(
            "manager_flight_deadline_policies",
            "survey",
            table =>
            {
                table.HasCheckConstraint(
                    "ck_mgr_deadline_policies_window",
                    "effective_to IS NULL OR effective_to > effective_from");
                table.HasCheckConstraint(
                    "ck_mgr_deadline_policies_days_range",
                    "min_allowed_deadline_days BETWEEN 1 AND 90 AND max_allowed_deadline_days BETWEEN min_allowed_deadline_days AND 180 AND default_deadline_days BETWEEN min_allowed_deadline_days AND max_allowed_deadline_days AND default_deadline_days <= 90");
                table.HasCheckConstraint(
                    "ck_mgr_deadline_policies_version",
                    "version_number >= 1");
            });

        builder.HasKey(x => x.Id).HasName("pk_manager_flight_deadline_policies");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.VersionNumber).HasColumnName("version_number").HasColumnType("integer").IsRequired();
        builder.Property(x => x.PredecessorVersionId).HasColumnName("predecessor_version_id").HasColumnType("uuid");
        builder.Property(x => x.DefaultDeadlineDays).HasColumnName("default_deadline_days").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MinAllowedDeadlineDays).HasColumnName("min_allowed_deadline_days").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MaxAllowedDeadlineDays).HasColumnName("max_allowed_deadline_days").HasColumnType("integer").IsRequired();
        builder.Property(x => x.AllowPerOrderOverride).HasColumnName("allow_per_order_override").HasColumnType("boolean").IsRequired();
        builder.Property(x => x.TimeZoneId).HasColumnName("time_zone_id").HasColumnType("character varying(100)").HasMaxLength(100).IsRequired();
        builder.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("timestamp with time zone");
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasColumnType("character varying(100)").HasMaxLength(100).IsRequired();
        builder.Property(x => x.EvidenceReference).HasColumnName("evidence_reference").HasColumnType("character varying(500)").HasMaxLength(500);

        builder.HasIndex(x => x.VersionNumber)
            .HasDatabaseName("uq_mgr_deadline_policies_version")
            .IsUnique();

        builder.HasIndex(x => x.EffectiveFrom)
            .HasDatabaseName("ix_mgr_deadline_policies_effective")
            .IsDescending(true);

        builder.HasIndex(x => x.EffectiveTo)
            .HasDatabaseName("uq_mgr_deadline_policies_one_active")
            .HasFilter("effective_to IS NULL")
            .IsUnique()
            .AreNullsDistinct(false);

        builder.HasOne<ManagerFlightDeadlinePolicy>()
            .WithMany()
            .HasForeignKey(x => x.PredecessorVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_policies_predecessor");
    }
}
