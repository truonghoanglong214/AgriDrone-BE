using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations
{
    /// <inheritdoc />
    public partial class V3SurveyPricingConfigs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "v3_survey_pricing_configs",
                schema: "survey",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_number = table.Column<int>(type: "integer", nullable: false),
                    predecessor_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    hub_latitude = table.Column<double>(type: "double precision", nullable: false),
                    hub_longitude = table.Column<double>(type: "double precision", nullable: false),
                    free_radius_km = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    travel_rate_per_km = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    long_distance_threshold_km = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    long_distance_surcharge = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    max_service_radius_km = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    price_per_pole = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    min_trip_fee_map = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    min_trip_fee_combo = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    deposit_rate_on_floor = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                    cancellation_cutoff_hours = table.Column<int>(type: "integer", nullable: false),
                    health_claim_window_days = table.Column<int>(type: "integer", nullable: false),
                    map_claim_window_days = table.Column<int>(type: "integer", nullable: false),
                    reflight_schedule_window_days = table.Column<int>(type: "integer", nullable: false),
                    manager_commission_rate = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: false),
                    local_car_fuel_allowance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    monthly_fixed_cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reflight_reserve_per_flight = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    effective_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    evidence_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_v3_survey_pricing_configs", x => x.id);
                    table.CheckConstraint("ck_v3_survey_pricing_configs_hub_lat", "hub_latitude >= -90 AND hub_latitude <= 90");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_hub_lng", "hub_longitude >= -180 AND hub_longitude <= 180");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_prices", "price_per_pole > 0 AND min_trip_fee_map > 0 AND min_trip_fee_combo > 0");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_radii", "free_radius_km >= 0 AND long_distance_threshold_km >= free_radius_km AND max_service_radius_km >= long_distance_threshold_km");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_rates", "deposit_rate_on_floor > 0 AND deposit_rate_on_floor <= 1 AND manager_commission_rate >= 0 AND manager_commission_rate <= 1");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_version", "version_number >= 1");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_window", "effective_to IS NULL OR effective_to > effective_from");
                    table.CheckConstraint("ck_v3_survey_pricing_configs_windows", "cancellation_cutoff_hours >= 0 AND cancellation_cutoff_hours <= 168 AND health_claim_window_days >= 1 AND map_claim_window_days >= 1 AND reflight_schedule_window_days >= 1");
                    table.ForeignKey(
                        name: "fk_v3_survey_pricing_configs_predecessor",
                        column: x => x.predecessor_version_id,
                        principalSchema: "survey",
                        principalTable: "v3_survey_pricing_configs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_v3_survey_pricing_configs_effective",
                schema: "survey",
                table: "v3_survey_pricing_configs",
                column: "effective_from",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_v3_survey_pricing_configs_predecessor_version_id",
                schema: "survey",
                table: "v3_survey_pricing_configs",
                column: "predecessor_version_id");

            migrationBuilder.CreateIndex(
                name: "uq_v3_survey_pricing_configs_version",
                schema: "survey",
                table: "v3_survey_pricing_configs",
                column: "version_number",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "v3_survey_pricing_configs",
                schema: "survey");
        }
    }
}
