using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Configurations;

public sealed class SurveyOrderConfiguration : IEntityTypeConfiguration<SurveyOrder>
{
    public void Configure(EntityTypeBuilder<SurveyOrder> builder)
    {
        builder.ToTable(
            "survey_orders",
            "survey",
            table =>
            {
                table.HasCheckConstraint("ck_survey_orders_combo_component_booking",
                    "(booked_mapping_price_per_pole IS NULL AND booked_plant_health_price_per_pole IS NULL) OR " +
                    "(booked_mapping_price_per_pole IS NOT NULL AND booked_plant_health_price_per_pole IS NOT NULL AND " +
                    "scope = 'LEGACY' AND post_flight_settlement AND booked_service_price_id IS NOT NULL AND booked_price_per_pole IS NOT NULL AND " +
                    "booked_mapping_price_per_pole > 0 AND booked_plant_health_price_per_pole > 0 AND " +
                    "booked_mapping_price_per_pole = trunc(booked_mapping_price_per_pole) AND booked_plant_health_price_per_pole = trunc(booked_plant_health_price_per_pole) AND " +
                    "booked_price_per_pole = booked_mapping_price_per_pole + booked_plant_health_price_per_pole)");
                table.HasCheckConstraint("ck_survey_orders_combo_component_invoice",
                    "(confirmed_mapping_pole_count IS NULL AND confirmed_plant_health_pole_count IS NULL AND mapping_subtotal IS NULL AND plant_health_subtotal IS NULL AND combo_discount_amount IS NULL AND (booked_mapping_price_per_pole IS NULL OR final_price IS NULL)) OR " +
                    "(booked_mapping_price_per_pole IS NOT NULL AND booked_plant_health_price_per_pole IS NOT NULL AND confirmed_mapping_pole_count IS NOT NULL AND confirmed_plant_health_pole_count IS NOT NULL AND " +
                    "confirmed_mapping_pole_count > 0 AND confirmed_plant_health_pole_count > 0 AND confirmed_plant_health_pole_count <= confirmed_mapping_pole_count AND " +
                    "mapping_subtotal IS NOT NULL AND plant_health_subtotal IS NOT NULL AND combo_discount_amount IS NOT NULL AND combo_discount_percentage IS NOT NULL AND " +
                    "mapping_subtotal = confirmed_mapping_pole_count * booked_mapping_price_per_pole AND plant_health_subtotal = confirmed_plant_health_pole_count * booked_plant_health_price_per_pole AND " +
                    "final_price IS NOT NULL AND final_price = round((mapping_subtotal + plant_health_subtotal) * (1 - combo_discount_percentage / 100), 0) AND " +
                    "combo_discount_amount = mapping_subtotal + plant_health_subtotal - final_price AND " +
                    "original_final_price IS NOT NULL AND original_final_price = mapping_subtotal + plant_health_subtotal AND " +
                    "original_survey_service_price_id IS NOT NULL AND original_survey_service_price_id = booked_service_price_id AND " +
                    "confirmed_survey_pole_count IS NOT NULL AND confirmed_survey_pole_count = confirmed_plant_health_pole_count)");
                table.HasCheckConstraint("ck_survey_orders_area_positive", "confirmed_survey_area_ha IS NULL OR confirmed_survey_area_ha > 0");
                table.HasCheckConstraint(
                    "ck_survey_orders_price_nonnegative",
                    "(price_per_pole_snapshot IS NULL OR price_per_pole_snapshot > 0) AND " +
                    "(price_per_ha_snapshot IS NULL OR price_per_ha_snapshot > 0) AND " +
                    "(final_price IS NULL OR final_price >= 0)");
                table.HasCheckConstraint(
                    "ck_survey_orders_pole_count_positive",
                    "confirmed_survey_pole_count IS NULL OR confirmed_survey_pole_count > 0");
                table.HasCheckConstraint("ck_survey_orders_currency", "currency IS NULL OR currency ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint(
                    "ck_survey_orders_legacy_pricing_snapshot_complete",
                    "scope = 'V3' OR (confirmed_survey_area_ha IS NULL AND price_per_ha_snapshot IS NULL) OR " +
                    "(confirmed_survey_area_ha IS NOT NULL AND price_per_ha_snapshot IS NOT NULL AND currency IS NOT NULL AND final_price IS NOT NULL AND scope_confirmed_by IS NOT NULL AND scope_confirmed_at IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_survey_orders_pole_count_snapshot_complete",
                    "(confirmed_survey_pole_count IS NULL AND pole_count_source IS NULL AND pole_count_evidence_reference IS NULL AND pole_count_confirmed_by IS NULL AND pole_count_confirmed_at IS NULL) OR " +
                    "(confirmed_survey_pole_count IS NOT NULL AND farm_boundary_version_id IS NOT NULL AND farm_base_map_version_id IS NOT NULL AND pole_count_source IS NOT NULL AND pole_count_confirmed_by IS NOT NULL AND pole_count_confirmed_at IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_survey_orders_pole_count_evidence",
                    "pole_count_evidence_reference IS NULL OR length(btrim(pole_count_evidence_reference)) > 0");
                table.HasCheckConstraint(
                    "ck_survey_orders_per_pole_pricing_snapshot_complete",
                    "scope = 'V3' OR (price_per_pole_snapshot IS NULL AND pricing_confirmed_by IS NULL AND pricing_confirmed_at IS NULL) OR " +
                    "(price_per_pole_snapshot IS NOT NULL AND survey_service_price_id IS NOT NULL AND confirmed_survey_pole_count IS NOT NULL AND farm_boundary_version_id IS NOT NULL AND farm_base_map_version_id IS NOT NULL AND pricing_confirmed_by IS NOT NULL AND pricing_confirmed_at IS NOT NULL AND currency IS NOT NULL AND final_price IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_survey_orders_pricing_mode",
                    "NOT (price_per_pole_snapshot IS NOT NULL AND price_per_ha_snapshot IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_survey_orders_final_price",
                    "booked_mapping_price_per_pole IS NOT NULL OR scope = 'V3' OR final_price IS NULL OR " +
                    "(price_per_pole_snapshot IS NOT NULL AND final_price = round(confirmed_survey_pole_count * price_per_pole_snapshot, 2)) OR " +
                    "(price_per_ha_snapshot IS NOT NULL AND final_price = round(confirmed_survey_area_ha * price_per_ha_snapshot, 2))");
                table.HasCheckConstraint(
                    "ck_survey_orders_original_commercial_snapshot",
                    "booked_mapping_price_per_pole IS NOT NULL OR (original_final_price IS NULL AND original_survey_service_price_id IS NULL AND original_confirmed_pole_count IS NULL AND original_price_per_pole_snapshot IS NULL) OR " +
                    "(original_final_price = round(original_confirmed_pole_count * original_price_per_pole_snapshot, 2) AND original_survey_service_price_id IS NOT NULL)");
                table.HasCheckConstraint("ck_survey_orders_previous_not_self", "previous_compatible_order_id IS NULL OR previous_compatible_order_id <> id");
                table.HasCheckConstraint(
                    "ck_survey_orders_previous_compatibility_decision",
                    "(previous_order_compatibility_policy_version IS NULL AND previous_order_compatibility_reason IS NULL) OR " +
                    "(length(btrim(previous_order_compatibility_policy_version)) > 0 AND length(btrim(previous_order_compatibility_reason)) > 0)");
                table.HasCheckConstraint(
                    "ck_survey_orders_deposit_nonnegative",
                    "deposit_amount >= 0");
                table.HasCheckConstraint(
                    "ck_survey_orders_remaining_amount_nonnegative",
                    "remaining_amount IS NULL OR remaining_amount >= 0");
                table.HasCheckConstraint(
                    "ck_survey_orders_deposit_consistency",
                    "scope = 'V3' OR (deposit_amount = 0 AND deposit_payment_status = 'PAID'::system.survey_payment_status) OR " +
                    "(deposit_amount > 0)");
                table.HasCheckConstraint(
                    "ck_survey_orders_scope_policy",
                    "(scope = 'LEGACY' AND business_policy_version_id IS NULL) OR " +
                    "(scope = 'V3' AND business_policy_version_id IS NOT NULL)");
                table.HasCheckConstraint(
                    "ck_survey_orders_v3_deposit",
                    "scope = 'LEGACY' OR (deposit_amount > 0 AND deposit_amount = FLOOR(deposit_amount))");
                table.HasCheckConstraint(
                    "ck_survey_orders_verified_billable_pole_count",
                    "verified_billable_pole_count IS NULL OR verified_billable_pole_count >= 0");
            });

        builder.HasKey(order => order.Id).HasName("pk_survey_orders");
        builder.HasAlternateKey(order => new { order.Id, order.TenantId, order.FarmId }).HasName("uq_survey_orders_id_tenant_farm");
        builder.HasAlternateKey(order => new { order.Id, order.FarmId }).HasName("uq_survey_orders_id_farm");
        builder.HasAlternateKey(order => new { order.Id, order.FarmId, order.SurveyServiceId }).HasName("uq_survey_orders_id_farm_service");

        builder.Property(order => order.Id).HasColumnName("id").HasColumnType("uuid").HasDefaultValueSql("gen_random_uuid()").ValueGeneratedOnAdd();
        builder.Property(order => order.Scope).HasColumnName("scope").HasColumnType("system.contract_scope").HasDefaultValue(ContractScope.Legacy).IsRequired();
        builder.Property(order => order.BusinessPolicyVersionId).HasColumnName("business_policy_version_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(order => order.OrderNumber).HasColumnName("order_number").HasColumnType("character varying(40)").HasMaxLength(40).IsRequired();
        builder.Property(order => order.TenantId).HasColumnName("tenant_id").HasColumnType("uuid");
        builder.Property(order => order.FarmId).HasColumnName("farm_id").HasColumnType("uuid");
        builder.Property(order => order.SurveyRequestId).HasColumnName("survey_request_id").HasColumnType("uuid");
        builder.Property(order => order.SurveyServiceId).HasColumnName("survey_service_id").HasColumnType("uuid");
        builder.Property(order => order.SurveyServicePriceId).HasColumnName("survey_service_price_id").HasColumnType("uuid");
        builder.Property(order => order.ConfirmedSurveyPoleCount)
            .HasConversion(
                value => value.HasValue ? value.Value.Value : (int?)null,
                value => value.HasValue
                    ? ConfirmedSurveyPoleCount.Create(value.Value)
                    : (ConfirmedSurveyPoleCount?)null)
            .HasColumnName("confirmed_survey_pole_count")
            .HasColumnType("integer");
        builder.Property(order => order.PricePerPoleSnapshot)
            .HasConversion(
                value => value.HasValue ? value.Value.Amount : (decimal?)null,
                value => value.HasValue
                    ? PricePerPole.Create(value.Value)
                    : (PricePerPole?)null)
            .HasColumnName("price_per_pole_snapshot")
            .HasColumnType("numeric(18,2)")
            .HasPrecision(18, 2);
        builder.Property(order => order.OriginalSurveyServicePriceId)
            .HasColumnName("original_survey_service_price_id")
            .HasColumnType("uuid");
        builder.Property(order => order.OriginalConfirmedPoleCount)
            .HasConversion(
                value => value.HasValue ? value.Value.Value : (int?)null,
                value => value.HasValue
                    ? ConfirmedSurveyPoleCount.Create(value.Value)
                    : (ConfirmedSurveyPoleCount?)null)
            .HasColumnName("original_confirmed_pole_count")
            .HasColumnType("integer");
        builder.Property(order => order.OriginalPricePerPoleSnapshot)
            .HasConversion(
                value => value.HasValue ? value.Value.Amount : (decimal?)null,
                value => value.HasValue
                    ? PricePerPole.Create(value.Value)
                    : (PricePerPole?)null)
            .HasColumnName("original_price_per_pole_snapshot")
            .HasColumnType("numeric(18,2)")
            .HasPrecision(18, 2);
        builder.Property(order => order.OriginalFinalPrice)
            .HasColumnName("original_final_price")
            .HasColumnType("numeric(18,2)")
            .HasPrecision(18, 2);
        builder.Property(order => order.FarmBoundaryVersionId).HasColumnName("farm_boundary_version_id").HasColumnType("uuid");
        builder.Property(order => order.FarmBaseMapVersionId).HasColumnName("farm_base_map_version_id").HasColumnType("uuid");
        builder.Property(order => order.BaselineMapVersionId).HasColumnName("baseline_map_version_id").HasColumnType("uuid");
        builder.Property(order => order.VerifiedBillablePoleCount).HasColumnName("verified_billable_pole_count").HasColumnType("integer");
        builder.Property(order => order.VerifiedPoleCountSnapshotId).HasColumnName("verified_pole_count_snapshot_id").HasColumnType("uuid");
        builder.Property(order => order.CountVerifiedBy).HasColumnName("count_verified_by").HasColumnType("uuid");
        builder.Property(order => order.CountVerifiedAt).HasColumnName("count_verified_at").HasColumnType("timestamp with time zone");
        builder.Property(order => order.BoundaryCaptureSessionId).HasColumnName("boundary_capture_session_id").HasColumnType("uuid");
        builder.Property(order => order.PoleCountSource).HasColumnName("pole_count_source").HasColumnType("system.survey_pole_count_source");
        builder.Property(order => order.PoleCountEvidenceReference).HasColumnName("pole_count_evidence_reference").HasColumnType("character varying(1000)").HasMaxLength(1000);
        builder.Property(order => order.PoleCountConfirmedBy).HasColumnName("pole_count_confirmed_by").HasColumnType("uuid");
        builder.Property(order => order.PoleCountConfirmedAt).HasColumnName("pole_count_confirmed_at").HasColumnType("timestamp with time zone");
        builder.Property(order => order.PricingConfirmedBy).HasColumnName("pricing_confirmed_by").HasColumnType("uuid");
        builder.Property(order => order.PricingConfirmedAt).HasColumnName("pricing_confirmed_at").HasColumnType("timestamp with time zone");
        builder.Property(order => order.CurrentInvoiceRevisionId).HasColumnName("current_invoice_revision_id").HasColumnType("uuid");
        builder.Property(order => order.CurrentApprovedResultRevisionId).HasColumnName("current_approved_result_revision_id").HasColumnType("uuid");
        builder.Property(order => order.ConfirmedSurveyAreaHa).HasColumnName("confirmed_survey_area_ha").HasColumnType("numeric(12,4)").HasPrecision(12, 4);
        builder.Property(order => order.PricePerHaSnapshot).HasColumnName("price_per_ha_snapshot").HasColumnType("numeric(18,2)").HasPrecision(18, 2);
        builder.Property(order => order.Currency).HasColumnName("currency").HasColumnType("character(3)").HasMaxLength(3).IsFixedLength();
        builder.Property(order => order.FinalPrice).HasColumnName("final_price").HasColumnType("numeric(18,2)").HasPrecision(18, 2);
        builder.Property(order => order.DepositPaymentStatus)
            .HasColumnName("deposit_payment_status")
            .HasColumnType("system.survey_payment_status")
            .HasSentinel((SurveyPaymentStatus)(-1))
            .IsRequired();
        builder.Property(order => order.DepositAmount)
            .HasColumnName("deposit_amount")
            .HasColumnType("numeric(18,2)")
            .HasPrecision(18, 2)
            .HasSentinel(-1m)
            .IsRequired();
        builder.Property(order => order.ComboDiscountPercentage)
            .HasColumnName("combo_discount_percentage")
            .HasColumnType("numeric(5,2)")
            .HasPrecision(5, 2);
        builder.Property(order => order.PostFlightSettlement).HasColumnName("post_flight_settlement").HasDefaultValue(false);
        builder.Property(order => order.BookedServicePriceId).HasColumnName("booked_service_price_id");
        builder.Property(order => order.BookedPricePerPole).HasColumnName("booked_price_per_pole").HasPrecision(18, 2);
        builder.Ignore(order => order.UsesComponentPricing);
        builder.Property(order => order.BookedMappingPricePerPole).HasColumnName("booked_mapping_price_per_pole").HasPrecision(18, 2);
        builder.Property(order => order.BookedPlantHealthPricePerPole).HasColumnName("booked_plant_health_price_per_pole").HasPrecision(18, 2);
        builder.Property(order => order.ConfirmedMappingPoleCount).HasColumnName("confirmed_mapping_pole_count");
        builder.Property(order => order.ConfirmedPlantHealthPoleCount).HasColumnName("confirmed_plant_health_pole_count");
        builder.Property(order => order.MappingSubtotal).HasColumnName("mapping_subtotal").HasPrecision(18, 2);
        builder.Property(order => order.PlantHealthSubtotal).HasColumnName("plant_health_subtotal").HasPrecision(18, 2);
        builder.Property(order => order.ComboDiscountAmount).HasColumnName("combo_discount_amount").HasPrecision(18, 2);
        builder.Property(order => order.BookedServiceType).HasColumnName("booked_service_type").HasColumnType("system.survey_service_type");
        builder.Property(order => order.ServiceReviewedAt).HasColumnName("service_reviewed_at");
        builder.Property(order => order.RemainingAmount)
            .HasColumnName("remaining_amount")
            .HasColumnType("numeric(18,2)")
            .HasPrecision(18, 2);
        builder.Property(order => order.DepositPaymentId)
            .HasColumnName("deposit_payment_id")
            .HasColumnType("uuid");
        builder.Property(order => order.DepositObligationId)
            .HasColumnName("deposit_obligation_id")
            .HasColumnType("uuid");
        builder.Property(order => order.DepositConfirmedAt)
            .HasColumnName("deposit_confirmed_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(order => order.ScopeConfirmedBy).HasColumnName("scope_confirmed_by").HasColumnType("uuid");
        builder.Property(order => order.ScopeConfirmedAt).HasColumnName("scope_confirmed_at").HasColumnType("timestamp with time zone");
        builder.Property(order => order.ScopeType)
            .HasColumnName("scope_type")
            .HasColumnType("system.survey_scope_type")
            .HasDefaultValue(SurveyScopeType.FarmWide)
            .IsRequired();
        builder.Property(order => order.RequiresBaselineMapping).HasColumnName("requires_baseline_mapping").HasColumnType("boolean");
        builder.Property(order => order.PreviousCompatibleOrderId).HasColumnName("previous_compatible_order_id").HasColumnType("uuid");
        builder.Property(order => order.PreviousOrderCompatibilityPolicyVersion)
            .HasColumnName("previous_order_compatibility_policy_version")
            .HasColumnType("character varying(100)")
            .HasMaxLength(100);
        builder.Property(order => order.PreviousOrderCompatibilityReason)
            .HasColumnName("previous_order_compatibility_reason")
            .HasColumnType("character varying(100)")
            .HasMaxLength(100);
        builder.Property(order => order.Status)
            .HasColumnName("status")
            .HasColumnType("system.survey_order_status")
            .HasSentinel((SurveyOrderStatus)(-1))
            .HasDefaultValueSql("'PENDING_BOUNDARY_VERIFICATION'::system.survey_order_status")
            .IsRequired();
        builder.Property(order => order.AssignedSystemManagerProfileId)
            .HasColumnName("assigned_system_manager_profile_id");
        builder.HasIndex(order => order.AssignedSystemManagerProfileId)
            .HasDatabaseName("ix_survey_orders_assigned_manager");
        builder.Property(order => order.CurrentManagerAssignmentId)
            .HasColumnName("current_manager_assignment_id");
        builder.HasIndex(order => order.CurrentManagerAssignmentId)
            .HasDatabaseName("ix_survey_orders_current_manager_assignment");
        builder.Property(order => order.Version).IsRowVersion();
        builder.Property(order => order.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("NOW()").IsRequired();
        builder.Property(order => order.LastOwnerConfirmedCaptureStartAt)
            .HasColumnName("last_owner_confirmed_capture_start_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(order => order.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("NOW()").IsRequired();

        builder.HasIndex(order => order.OrderNumber).HasDatabaseName("uq_survey_orders_number").IsUnique();
        builder.HasIndex(order => order.SurveyRequestId).HasDatabaseName("uq_survey_orders_request").IsUnique();
        builder.HasIndex(order => order.DepositObligationId)
            .HasDatabaseName("uq_survey_orders_deposit_obligation")
            .HasFilter("deposit_obligation_id IS NOT NULL")
            .IsUnique();
        builder.HasIndex(order => new { order.TenantId, order.FarmId, order.Status }).HasDatabaseName("ix_survey_orders_manager_work_queue");
        builder.HasIndex(order => new { order.FarmId, order.SurveyServiceId, order.CreatedAt }).HasDatabaseName("ix_survey_orders_farm_service_history").IsDescending(false, false, true);

        builder.HasOne(order => order.SurveyRequest).WithOne().HasForeignKey<SurveyOrder>(order => order.SurveyRequestId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_survey_orders_requests_request_id");
        builder.HasOne(order => order.SurveyService).WithMany().HasForeignKey(order => order.SurveyServiceId).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_survey_orders_services_service_id");
        builder.HasOne(order => order.SurveyServicePrice).WithMany().HasForeignKey(order => new { order.SurveyServicePriceId, order.SurveyServiceId }).HasPrincipalKey(price => new { price.Id, price.SurveyServiceId }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_survey_orders_price_same_service");
        builder.HasOne(order => order.PreviousCompatibleOrder).WithMany().HasForeignKey(order => new { order.PreviousCompatibleOrderId, order.FarmId, order.SurveyServiceId }).HasPrincipalKey(order => new { order.Id, order.FarmId, order.SurveyServiceId }).OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_survey_orders_previous_same_farm_service");

        builder.HasOne<BusinessPolicyVersion>()
            .WithMany()
            .HasForeignKey(order => order.BusinessPolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_business_policy_version");

        builder.HasOne(order => order.CurrentInvoiceRevision)
            .WithMany()
            .HasForeignKey(order => new { order.CurrentInvoiceRevisionId, order.Id, order.TenantId, order.FarmId })
            .HasPrincipalKey(i => new { i.Id, i.SurveyOrderId, i.TenantId, i.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_current_invoice_revision_scope");

        builder.HasOne(order => order.CurrentApprovedResultRevision)
            .WithMany()
            .HasForeignKey(order => new { order.CurrentApprovedResultRevisionId, order.Id, order.TenantId, order.FarmId })
            .HasPrincipalKey(r => new { r.Id, r.SurveyOrderId, r.TenantId, r.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_current_approved_result_scope");


        builder.HasMany(order => order.ZoneScopes)
            .WithOne()
            .HasForeignKey(scope => new { scope.SurveyOrderId, scope.FarmId })
            .HasPrincipalKey(order => new { order.Id, order.FarmId })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_survey_order_zone_scopes_order_farm");
    }
}
