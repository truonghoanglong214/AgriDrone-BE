using System;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

public partial class V3OwnerConfirmedCaptureStart : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "last_owner_confirmed_capture_start_at",
            schema: "survey",
            table: "survey_orders",
            type: "timestamp with time zone",
            nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "last_owner_confirmed_capture_start_at",
            schema: "survey",
            table: "survey_orders");
}
