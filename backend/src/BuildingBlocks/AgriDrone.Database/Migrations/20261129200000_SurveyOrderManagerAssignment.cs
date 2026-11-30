using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261129200000_SurveyOrderManagerAssignment")]
public sealed class SurveyOrderManagerAssignment : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE survey.survey_orders
            ADD COLUMN assigned_system_manager_profile_id uuid
            REFERENCES identity.system_manager_profiles(id) ON DELETE RESTRICT;

        CREATE INDEX ix_survey_orders_assigned_manager
            ON survey.survey_orders(assigned_system_manager_profile_id);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE survey.survey_orders DROP COLUMN assigned_system_manager_profile_id;
        """);
}
