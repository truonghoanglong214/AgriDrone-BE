using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

/// <summary>
/// Drops legacy V1/V2 Survey tables, obsolete foreign-key columns, and enum types
/// replaced by the V3 commercial policy, capture attempt, review, and invoice model.
/// </summary>
public partial class V3CleanupDropLegacySurveyTables : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_ai_jobs_harvest_readiness_criterion_version",
            schema: "mission",
            table: "ai_processing_jobs");

        migrationBuilder.DropIndex(
            name: "ix_ai_jobs_harvest_readiness_criterion",
            schema: "mission",
            table: "ai_processing_jobs");

        migrationBuilder.DropCheckConstraint(
            name: "ck_ai_job_harvest_criterion_snapshot",
            schema: "mission",
            table: "ai_processing_jobs");

        migrationBuilder.DropColumn(
            name: "harvest_readiness_criterion_id",
            schema: "mission",
            table: "ai_processing_jobs");

        migrationBuilder.DropColumn(
            name: "harvest_readiness_criterion_version_number",
            schema: "mission",
            table: "ai_processing_jobs");

        migrationBuilder.DropColumn(
            name: "baseline_route_plan_id",
            schema: "survey",
            table: "survey_orders");

        migrationBuilder.DropTable(
            name: "adjustment_settlements",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "price_adjustments",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "scope_adjustments",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "extra_flight_requests",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "harvest_readiness_assessments",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "harvest_readiness_criteria",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "baseline_route_plan_references",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "survey_combo_discount_policies",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "survey_deposit_policies",
            schema: "survey");

        migrationBuilder.Sql(
            """
            DROP TYPE IF EXISTS system.price_adjustment_status;
            DROP TYPE IF EXISTS system.harvest_readiness_review_status;
            DROP TYPE IF EXISTS system.harvest_readiness_criterion_status;
            DROP TYPE IF EXISTS system.harvest_readiness_granularity;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException(
            "V3CleanupDropLegacySurveyTables is an irreversible cleanup migration. Restore from database backup to revert.");
}
