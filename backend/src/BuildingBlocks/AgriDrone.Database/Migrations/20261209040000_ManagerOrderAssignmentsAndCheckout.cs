using System;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

public partial class ManagerOrderAssignmentsAndCheckout : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:system.survey_order_manager_assignment_status", "ASSIGNED,ACCEPTED,REJECTED,CHECKED_OUT,REASSIGNED,CANCELLED");

        migrationBuilder.AddColumn<Guid>(
            name: "current_manager_assignment_id",
            schema: "survey",
            table: "survey_orders",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_survey_orders_current_manager_assignment",
            schema: "survey",
            table: "survey_orders",
            column: "current_manager_assignment_id");

        migrationBuilder.CreateTable(
            name: "survey_order_manager_assignments",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                survey_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                system_manager_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<SurveyOrderManagerAssignmentStatus>(type: "system.survey_order_manager_assignment_status", nullable: false),
                assigned_by = table.Column<Guid>(type: "uuid", nullable: false),
                assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                assignment_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                accept_operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                accept_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                reject_operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                checked_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                checkout_operation_id = table.Column<Guid>(type: "uuid", nullable: true),
                checkout_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                release_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_survey_order_manager_assignments", x => x.id);
                table.ForeignKey(
                    name: "fk_order_mgr_assignments_assigned_by",
                    column: x => x.assigned_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_mgr_assignments_farm",
                    columns: x => new { x.farm_id, x.tenant_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "id", "tenant_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_mgr_assignments_manager_profile",
                    column: x => x.system_manager_profile_id,
                    principalSchema: "identity",
                    principalTable: "system_manager_profiles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_mgr_assignments_survey_order",
                    column: x => x.survey_order_id,
                    principalSchema: "survey",
                    principalTable: "survey_orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_mgr_assignments_tenant",
                    column: x => x.tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_survey_order_manager_assignments_assigned_by",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "assigned_by");

        migrationBuilder.CreateIndex(
            name: "IX_survey_order_manager_assignments_farm_id_tenant_id",
            schema: "survey",
            table: "survey_order_manager_assignments",
            columns: new[] { "farm_id", "tenant_id" });

        migrationBuilder.CreateIndex(
            name: "ix_order_mgr_assignments_profile_status",
            schema: "survey",
            table: "survey_order_manager_assignments",
            columns: new[] { "system_manager_profile_id", "status" });

        migrationBuilder.CreateIndex(
            name: "uq_order_mgr_assignments_one_active_per_manager",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "system_manager_profile_id",
            unique: true,
            filter: "status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)");

        migrationBuilder.CreateIndex(
            name: "uq_order_mgr_assignments_one_active_per_order",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "survey_order_id",
            unique: true,
            filter: "status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)");

        migrationBuilder.CreateIndex(
            name: "uq_order_mgr_assignments_operation",
            schema: "survey",
            table: "survey_order_manager_assignments",
            columns: new[] { "survey_order_id", "operation_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_survey_order_manager_assignments_tenant_id",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "tenant_id");

        // Safe historical backfill: pick at most ONE newest active open V3 order per manager
        // so uq_order_mgr_assignments_one_active_per_manager never fails on pre-existing seed/test rows.
        migrationBuilder.Sql("""
            WITH open_v3_candidates AS (
                SELECT DISTINCT ON (effective_profile_id)
                    gen_random_uuid() AS assignment_id,
                    so.id AS order_id,
                    so.tenant_id,
                    so.farm_id,
                    effective_profile_id AS profile_id,
                    COALESCE(fma.assigned_by, p.user_id) AS assigned_by,
                    so.created_at AS assigned_at
                FROM survey.survey_orders so
                LEFT JOIN identity.farm_manager_assignments fma
                    ON so.assigned_system_manager_profile_id IS NULL
                   AND fma.tenant_id = so.tenant_id
                   AND fma.farm_id = so.farm_id
                   AND fma.ended_at IS NULL
                JOIN identity.system_manager_profiles p
                    ON p.id = COALESCE(so.assigned_system_manager_profile_id, fma.system_manager_profile_id)
                CROSS JOIN LATERAL (
                    SELECT COALESCE(so.assigned_system_manager_profile_id, fma.system_manager_profile_id) AS effective_profile_id
                ) resolved
                WHERE so.scope = 'V3'::system.contract_scope
                  AND so.status NOT IN (
                      'COMPLETED'::system.survey_order_status,
                      'CANCELLED'::system.survey_order_status
                  )
                ORDER BY effective_profile_id, so.updated_at DESC, so.created_at DESC, so.id DESC
            ),
            inserted AS (
                INSERT INTO survey.survey_order_manager_assignments (
                    id,
                    survey_order_id,
                    tenant_id,
                    farm_id,
                    system_manager_profile_id,
                    status,
                    assigned_by,
                    assigned_at,
                    assignment_reason,
                    operation_id,
                    accepted_at,
                    accept_operation_id,
                    accept_note,
                    created_at,
                    updated_at
                )
                SELECT
                    c.assignment_id,
                    c.order_id,
                    c.tenant_id,
                    c.farm_id,
                    c.profile_id,
                    'ACCEPTED'::system.survey_order_manager_assignment_status,
                    c.assigned_by,
                    c.assigned_at,
                    'Historical open V3 order backfill',
                    gen_random_uuid(),
                    c.assigned_at,
                    gen_random_uuid(),
                    'Auto-accepted from legacy open assignment',
                    NOW(),
                    NOW()
                FROM open_v3_candidates c
                RETURNING id, survey_order_id, system_manager_profile_id
            ),
            updated_orders AS (
                UPDATE survey.survey_orders so
                SET assigned_system_manager_profile_id = i.system_manager_profile_id,
                    current_manager_assignment_id = i.id
                FROM inserted i
                WHERE so.id = i.survey_order_id
                RETURNING i.system_manager_profile_id
            )
            UPDATE identity.system_manager_profiles p
            SET availability = 'BUSY'::system.system_manager_availability_status,
                updated_at = NOW(),
                version = p.version + 1
            FROM updated_orders uo
            WHERE p.id = uo.system_manager_profile_id
              AND p.status = 'ACTIVE'::system.system_manager_profile_status
              AND p.availability = 'AVAILABLE'::system.system_manager_availability_status;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "survey_order_manager_assignments",
            schema: "survey");

        migrationBuilder.DropIndex(
            name: "ix_survey_orders_current_manager_assignment",
            schema: "survey",
            table: "survey_orders");

        migrationBuilder.DropColumn(
            name: "current_manager_assignment_id",
            schema: "survey",
            table: "survey_orders");

        migrationBuilder.Sql("DROP TYPE IF EXISTS system.survey_order_manager_assignment_status;");
    }
}
