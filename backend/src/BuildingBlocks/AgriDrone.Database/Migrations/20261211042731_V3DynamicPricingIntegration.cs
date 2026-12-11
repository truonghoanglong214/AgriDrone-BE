using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations
{
    /// <inheritdoc />
    public partial class V3DynamicPricingIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_survey_invoice_revisions_amounts",
                schema: "survey",
                table: "survey_invoice_revisions");

            migrationBuilder.AddColumn<string>(
                name: "changed_section",
                schema: "survey",
                table: "v3_survey_pricing_configs",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "ALL");

            migrationBuilder.AddColumn<decimal>(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "survey_invoice_revisions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "travel_fee",
                schema: "survey",
                table: "survey_invoice_revisions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "deposit_service_part",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "distance_km",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "numeric(10,1)",
                precision: 10,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "distance_source",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "estimated_service_fee",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "overridden_at",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "overridden_by",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "override_reason",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pricing_config_id",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pricing_config_version",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "travel_fee",
                schema: "survey",
                table: "request_quote_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "deposit_service_part",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "distance_km",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "numeric(10,1)",
                precision: 10,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "distance_source",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "health_claim_window_days",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "map_claim_window_days",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pricing_config_id",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pricing_config_version",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "travel_fee",
                schema: "survey",
                table: "order_commercial_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_v3_survey_pricing_configs_section",
                schema: "survey",
                table: "v3_survey_pricing_configs",
                sql: "changed_section IN ('ALL', 'SERVICE_PRICING', 'TRAVEL', 'OPERATIONAL_WINDOWS', 'OPERATING_COSTS')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_survey_invoice_revisions_amounts",
                schema: "survey",
                table: "survey_invoice_revisions",
                sql: "minimum_trip_fee >= 0 AND minimum_trip_fee = FLOOR(minimum_trip_fee) AND travel_fee >= 0 AND travel_fee = FLOOR(travel_fee) AND total_amount >= 0 AND total_amount = FLOOR(total_amount) AND total_amount = (CASE WHEN verified_billable_pole_count = 0 THEN 0 ELSE GREATEST(minimum_trip_fee, CASE WHEN plant_health_pole_count IS NULL THEN verified_billable_pole_count * price_per_pole ELSE verified_billable_pole_count * mapping_price_per_pole + plant_health_pole_count * plant_health_price_per_pole END) END) + travel_fee AND valid_allocated_deposit_net >= 0 AND valid_allocated_deposit_net = FLOOR(valid_allocated_deposit_net) AND due_amount >= 0 AND due_amount = FLOOR(due_amount) AND due_amount = GREATEST(0, total_amount - valid_allocated_deposit_net) AND overpayment_amount >= 0 AND overpayment_amount = FLOOR(overpayment_amount) AND overpayment_amount = GREATEST(0, valid_allocated_deposit_net - total_amount)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_v3_survey_pricing_configs_section",
                schema: "survey",
                table: "v3_survey_pricing_configs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_survey_invoice_revisions_amounts",
                schema: "survey",
                table: "survey_invoice_revisions");

            migrationBuilder.DropColumn(
                name: "changed_section",
                schema: "survey",
                table: "v3_survey_pricing_configs");

            migrationBuilder.DropColumn(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "survey_invoice_revisions");

            migrationBuilder.DropColumn(
                name: "travel_fee",
                schema: "survey",
                table: "survey_invoice_revisions");

            migrationBuilder.DropColumn(
                name: "deposit_service_part",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "distance_km",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "distance_source",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "estimated_service_fee",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "overridden_at",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "overridden_by",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "override_reason",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "pricing_config_id",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "pricing_config_version",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "travel_fee",
                schema: "survey",
                table: "request_quote_snapshots");

            migrationBuilder.DropColumn(
                name: "deposit_service_part",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "distance_km",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "distance_source",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "health_claim_window_days",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "map_claim_window_days",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "minimum_trip_fee",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "pricing_config_id",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "pricing_config_version",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.DropColumn(
                name: "travel_fee",
                schema: "survey",
                table: "order_commercial_snapshots");

            migrationBuilder.AddCheckConstraint(
                name: "ck_survey_invoice_revisions_amounts",
                schema: "survey",
                table: "survey_invoice_revisions",
                sql: "total_amount >= 0 AND total_amount = FLOOR(total_amount) AND total_amount = CASE WHEN plant_health_pole_count IS NULL THEN verified_billable_pole_count * price_per_pole ELSE verified_billable_pole_count * mapping_price_per_pole + plant_health_pole_count * plant_health_price_per_pole END AND valid_allocated_deposit_net >= 0 AND valid_allocated_deposit_net = FLOOR(valid_allocated_deposit_net) AND due_amount >= 0 AND due_amount = FLOOR(due_amount) AND due_amount = GREATEST(0, total_amount - valid_allocated_deposit_net) AND overpayment_amount >= 0 AND overpayment_amount = FLOOR(overpayment_amount) AND overpayment_amount = GREATEST(0, valid_allocated_deposit_net - total_amount)");
        }
    }
}
