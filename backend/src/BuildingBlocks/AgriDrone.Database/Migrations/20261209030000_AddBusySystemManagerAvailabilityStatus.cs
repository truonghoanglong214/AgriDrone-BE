using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

public partial class AddBusySystemManagerAvailabilityStatus : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TYPE system.system_manager_availability_status ADD VALUE IF NOT EXISTS 'BUSY';",
            suppressTransaction: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // PostgreSQL does not support dropping an individual enum value cleanly without recreating the type.
    }
}
