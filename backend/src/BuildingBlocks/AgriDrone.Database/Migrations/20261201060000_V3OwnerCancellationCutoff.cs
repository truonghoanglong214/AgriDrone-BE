using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

public partial class V3OwnerCancellationCutoff : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "owner_cancellation_cutoff_hours",
            schema: "survey",
            table: "cancellation_policies",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "owner_cancellation_cutoff_hours",
            schema: "survey",
            table: "order_commercial_snapshots",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        // Existing records read as zero. Writers must provide the hours for new records.
        migrationBuilder.Sql("""
            ALTER TABLE survey.cancellation_policies ALTER COLUMN owner_cancellation_cutoff_hours DROP DEFAULT;
            ALTER TABLE survey.order_commercial_snapshots ALTER COLUMN owner_cancellation_cutoff_hours DROP DEFAULT;
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_cancellation_policies_owner_cutoff_hours",
            schema: "survey",
            table: "cancellation_policies",
            sql: "owner_cancellation_cutoff_hours BETWEEN 0 AND 168");

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_commercial_snapshots_owner_cutoff_hours",
            schema: "survey",
            table: "order_commercial_snapshots",
            sql: "owner_cancellation_cutoff_hours BETWEEN 0 AND 168");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_order_commercial_snapshots_owner_cutoff_hours",
            schema: "survey",
            table: "order_commercial_snapshots");

        migrationBuilder.DropCheckConstraint(
            name: "ck_cancellation_policies_owner_cutoff_hours",
            schema: "survey",
            table: "cancellation_policies");

        migrationBuilder.DropColumn(
            name: "owner_cancellation_cutoff_hours",
            schema: "survey",
            table: "order_commercial_snapshots");

        migrationBuilder.DropColumn(
            name: "owner_cancellation_cutoff_hours",
            schema: "survey",
            table: "cancellation_policies");
    }
}
