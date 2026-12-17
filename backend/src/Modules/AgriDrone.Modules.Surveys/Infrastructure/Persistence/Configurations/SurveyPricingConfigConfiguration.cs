using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class SurveyPricingConfigConfiguration : IEntityTypeConfiguration<SurveyPricingConfig>
{
    public void Configure(EntityTypeBuilder<SurveyPricingConfig> builder)
    {
        builder.ToTable(
            "v3_survey_pricing_configs",
            "survey",
            table =>
            {
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_version", "version_number >= 1");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_window", "effective_to IS NULL OR effective_to > effective_from");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_hub_lat", "hub_latitude >= -90 AND hub_latitude <= 90");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_hub_lng", "hub_longitude >= -180 AND hub_longitude <= 180");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_prices", "price_per_pole > 0 AND min_trip_fee_map > 0 AND min_trip_fee_combo > 0");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_radii", "free_radius_km >= 0 AND long_distance_threshold_km >= free_radius_km AND max_service_radius_km >= long_distance_threshold_km");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_rates", "deposit_rate_on_floor > 0 AND deposit_rate_on_floor <= 1 AND manager_commission_rate >= 0 AND manager_commission_rate <= 1");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_windows", "cancellation_cutoff_hours >= 0 AND cancellation_cutoff_hours <= 168 AND health_claim_window_days >= 1 AND map_claim_window_days >= 1 AND reflight_schedule_window_days >= 1");
                table.HasCheckConstraint("ck_v3_survey_pricing_configs_section", "changed_section IN ('ALL', 'SERVICE_PRICING', 'TRAVEL', 'OPERATIONAL_WINDOWS', 'OPERATING_COSTS')");
            });

        builder.HasKey(x => x.Id).HasName("pk_v3_survey_pricing_configs");
        builder.Property(x => x.Id).HasColumnName("id").HasColumnType("uuid");
        builder.Property(x => x.VersionNumber).HasColumnName("version_number").HasColumnType("integer").IsRequired();
        builder.Property(x => x.PredecessorVersionId).HasColumnName("predecessor_version_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(x => x.ChangedSection).HasColumnName("changed_section").HasColumnType("character varying(32)").HasMaxLength(32).HasDefaultValue(SurveyPricingConfig.SectionAll).IsRequired();

        builder.Property(x => x.HubLatitude).HasColumnName("hub_latitude").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.HubLongitude).HasColumnName("hub_longitude").HasColumnType("double precision").IsRequired();
        builder.Property(x => x.PricePerPole).HasColumnName("price_per_pole").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.MinTripFeeMap).HasColumnName("min_trip_fee_map").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.MinTripFeeCombo).HasColumnName("min_trip_fee_combo").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.FreeRadiusKm).HasColumnName("free_radius_km").HasColumnType("numeric(10,2)").HasPrecision(10, 2).IsRequired();
        builder.Property(x => x.TravelRatePerKm).HasColumnName("travel_rate_per_km").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.LongDistanceThresholdKm).HasColumnName("long_distance_threshold_km").HasColumnType("numeric(10,2)").HasPrecision(10, 2).IsRequired();
        builder.Property(x => x.LongDistanceSurcharge).HasColumnName("long_distance_surcharge").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.MaxServiceRadiusKm).HasColumnName("max_service_radius_km").HasColumnType("numeric(10,2)").HasPrecision(10, 2).IsRequired();
        builder.Property(x => x.DepositRateOnFloor).HasColumnName("deposit_rate_on_floor").HasColumnType("numeric(5,4)").HasPrecision(5, 4).IsRequired();

        builder.Property(x => x.CancellationCutoffHours).HasColumnName("cancellation_cutoff_hours").HasColumnType("integer").IsRequired();
        builder.Property(x => x.HealthClaimWindowDays).HasColumnName("health_claim_window_days").HasColumnType("integer").IsRequired();
        builder.Property(x => x.MapClaimWindowDays).HasColumnName("map_claim_window_days").HasColumnType("integer").IsRequired();
        builder.Property(x => x.ReflightScheduleWindowDays).HasColumnName("reflight_schedule_window_days").HasColumnType("integer").IsRequired();

        builder.Property(x => x.ManagerCommissionRate).HasColumnName("manager_commission_rate").HasColumnType("numeric(5,4)").HasPrecision(5, 4).IsRequired();
        builder.Property(x => x.LocalCarFuelAllowance).HasColumnName("local_car_fuel_allowance").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.MonthlyFixedCost).HasColumnName("monthly_fixed_cost").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.ReflightReservePerFlight).HasColumnName("reflight_reserve_per_flight").HasColumnType("numeric(18,2)").HasPrecision(18, 2).IsRequired();

        builder.Property(x => x.Currency).HasColumnName("currency").HasColumnType("character(3)").HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(x => x.EffectiveFrom).HasColumnName("effective_from").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.EffectiveTo).HasColumnName("effective_to").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").HasColumnType("uuid").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(x => x.ReasonCode).HasColumnName("reason_code").HasColumnType("character varying(100)").HasMaxLength(100).IsRequired();
        builder.Property(x => x.EvidenceReference).HasColumnName("evidence_reference").HasColumnType("character varying(500)").HasMaxLength(500).IsRequired(false);

        builder.Ignore(x => x.RawImageRetentionDays);

        builder.HasIndex(x => x.VersionNumber)
            .HasDatabaseName("uq_v3_survey_pricing_configs_version")
            .IsUnique();

        builder.HasIndex(x => x.EffectiveFrom)
            .HasDatabaseName("ix_v3_survey_pricing_configs_effective")
            .IsDescending(true);

        builder.HasOne<SurveyPricingConfig>()
            .WithMany()
            .HasForeignKey(x => x.PredecessorVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_v3_survey_pricing_configs_predecessor");
    }
}

