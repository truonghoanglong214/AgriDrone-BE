using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261130140000_SurveyRealtimeSignals")]
public sealed class SurveyRealtimeSignals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(SurveyRealtimeSql.Create);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(SurveyRealtimeSql.Drop);
}
