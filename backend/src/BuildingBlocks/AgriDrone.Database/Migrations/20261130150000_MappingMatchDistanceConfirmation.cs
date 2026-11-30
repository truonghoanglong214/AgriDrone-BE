using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261130150000_MappingMatchDistanceConfirmation")]
public sealed class MappingMatchDistanceConfirmation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<bool>(
            name: "match_distance_override_confirmed",
            schema: "farm",
            table: "mapping_candidates",
            type: "boolean",
            nullable: false,
            defaultValue: false);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "match_distance_override_confirmed",
            schema: "farm",
            table: "mapping_candidates");
}
