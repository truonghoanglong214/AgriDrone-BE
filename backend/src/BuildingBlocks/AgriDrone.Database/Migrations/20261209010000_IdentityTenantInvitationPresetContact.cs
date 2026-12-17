using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

/// <summary>
/// Adds optional preset contact fields (full name and Vietnamese phone) on tenant invitations
/// carried forward from approved NewCustomer survey requests.
/// </summary>
public partial class IdentityTenantInvitationPresetContact : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "preset_full_name",
            schema: "identity",
            table: "tenant_invitations",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "preset_phone",
            schema: "identity",
            table: "tenant_invitations",
            type: "character varying(15)",
            maxLength: 15,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "preset_phone",
            schema: "identity",
            table: "tenant_invitations");

        migrationBuilder.DropColumn(
            name: "preset_full_name",
            schema: "identity",
            table: "tenant_invitations");
    }
}
