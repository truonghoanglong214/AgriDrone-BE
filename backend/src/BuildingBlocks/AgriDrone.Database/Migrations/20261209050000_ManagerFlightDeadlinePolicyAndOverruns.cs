using System;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

public partial class ManagerFlightDeadlinePolicyAndOverruns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:system.manager_deadline_overrun_kind", "EXTENSION_REQUEST,OVERRUN_EXPLANATION")
            .Annotation("Npgsql:Enum:system.manager_deadline_overrun_review_status", "PENDING_ADMIN_REVIEW,APPROVED,REJECTED");

        migrationBuilder.CreateTable(
            name: "manager_flight_deadline_policies",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version_number = table.Column<int>(type: "integer", nullable: false),
                predecessor_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                default_deadline_days = table.Column<int>(type: "integer", nullable: false),
                min_allowed_deadline_days = table.Column<int>(type: "integer", nullable: false),
                max_allowed_deadline_days = table.Column<int>(type: "integer", nullable: false),
                allow_per_order_override = table.Column<bool>(type: "boolean", nullable: false),
                time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                effective_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reason_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                evidence_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_manager_flight_deadline_policies", x => x.id);
                table.CheckConstraint(
                    "ck_mgr_deadline_policies_days_range",
                    "min_allowed_deadline_days BETWEEN 1 AND 90 AND max_allowed_deadline_days BETWEEN min_allowed_deadline_days AND 180 AND default_deadline_days BETWEEN min_allowed_deadline_days AND max_allowed_deadline_days AND default_deadline_days <= 90");
                table.CheckConstraint(
                    "ck_mgr_deadline_policies_version",
                    "version_number >= 1");
                table.CheckConstraint(
                    "ck_mgr_deadline_policies_window",
                    "effective_to IS NULL OR effective_to > effective_from");
                table.ForeignKey(
                    name: "fk_mgr_deadline_policies_created_by",
                    column: x => x.created_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_policies_predecessor",
                    column: x => x.predecessor_version_id,
                    principalSchema: "survey",
                    principalTable: "manager_flight_deadline_policies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_policies_created_by",
            schema: "survey",
            table: "manager_flight_deadline_policies",
            column: "created_by");

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_policies_effective",
            schema: "survey",
            table: "manager_flight_deadline_policies",
            column: "effective_from",
            descending: [true]);

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_policies_predecessor",
            schema: "survey",
            table: "manager_flight_deadline_policies",
            column: "predecessor_version_id");

        migrationBuilder.CreateIndex(
            name: "uq_mgr_deadline_policies_one_active",
            schema: "survey",
            table: "manager_flight_deadline_policies",
            column: "effective_to",
            unique: true,
            filter: "effective_to IS NULL")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "uq_mgr_deadline_policies_version",
            schema: "survey",
            table: "manager_flight_deadline_policies",
            column: "version_number",
            unique: true);

        migrationBuilder.AddColumn<Guid>(
            name: "flight_deadline_policy_version_id",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "flight_deadline_days",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "initial_flight_deadline_at",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "current_flight_deadline_at",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "deadline_local_date",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "deadline_time_zone_id",
            schema: "survey",
            table: "survey_order_manager_assignments",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_order_mgr_assignments_deadline_policy",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "flight_deadline_policy_version_id");

        migrationBuilder.AddForeignKey(
            name: "fk_order_mgr_assignments_deadline_policy",
            schema: "survey",
            table: "survey_order_manager_assignments",
            column: "flight_deadline_policy_version_id",
            principalSchema: "survey",
            principalTable: "manager_flight_deadline_policies",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_mgr_assignments_deadline_all_or_none",
            schema: "survey",
            table: "survey_order_manager_assignments",
            sql: "(flight_deadline_policy_version_id IS NULL AND flight_deadline_days IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL AND deadline_time_zone_id IS NULL) OR (flight_deadline_policy_version_id IS NOT NULL AND flight_deadline_days BETWEEN 1 AND 180 AND initial_flight_deadline_at IS NOT NULL AND current_flight_deadline_at IS NOT NULL AND deadline_local_date IS NOT NULL AND deadline_time_zone_id IS NOT NULL)");

        migrationBuilder.CreateTable(
            name: "manager_flight_deadline_overruns",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                survey_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                system_manager_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<ManagerDeadlineOverrunKind>(type: "system.manager_deadline_overrun_kind", nullable: false),
                reason_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                reason_description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                evidence_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                evidence_summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                overdue_duration_minutes = table.Column<int>(type: "integer", nullable: false),
                deadline_at_submission_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                requested_extension_days = table.Column<int>(type: "integer", nullable: true),
                operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                review_status = table.Column<ManagerDeadlineOverrunReviewStatus>(type: "system.manager_deadline_overrun_review_status", nullable: false),
                reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                review_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                approved_extension_days = table.Column<int>(type: "integer", nullable: true),
                new_flight_deadline_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_manager_flight_deadline_overruns", x => x.id);
                table.CheckConstraint(
                    "ck_mgr_deadline_overruns_extension_days",
                    "(requested_extension_days IS NULL OR requested_extension_days BETWEEN 1 AND 90) AND (approved_extension_days IS NULL OR approved_extension_days BETWEEN 1 AND 180)");
                table.CheckConstraint(
                    "ck_mgr_deadline_overruns_overdue_nonnegative",
                    "overdue_duration_minutes >= 0");
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_assignment",
                    column: x => x.assignment_id,
                    principalSchema: "survey",
                    principalTable: "survey_order_manager_assignments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_farm",
                    columns: x => new { x.farm_id, x.tenant_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "id", "tenant_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_manager_profile",
                    column: x => x.system_manager_profile_id,
                    principalSchema: "identity",
                    principalTable: "system_manager_profiles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_order",
                    column: x => x.survey_order_id,
                    principalSchema: "survey",
                    principalTable: "survey_orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_reviewed_by",
                    column: x => x.reviewed_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_submitted_by",
                    column: x => x.submitted_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_mgr_deadline_overruns_tenant",
                    column: x => x.tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_assignment_status",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            columns: new[] { "assignment_id", "review_status" });

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_farm_tenant",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            columns: new[] { "farm_id", "tenant_id" });

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_manager_profile",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            column: "system_manager_profile_id");

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_order_status",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            columns: new[] { "survey_order_id", "review_status" });

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_reviewed_by",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            column: "reviewed_by");

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_submitted_by",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            column: "submitted_by");

        migrationBuilder.CreateIndex(
            name: "ix_mgr_deadline_overruns_tenant",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "uq_mgr_deadline_overruns_operation",
            schema: "survey",
            table: "manager_flight_deadline_overruns",
            columns: new[] { "assignment_id", "operation_id" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "manager_flight_deadline_overruns",
            schema: "survey");

        migrationBuilder.DropCheckConstraint(
            name: "ck_order_mgr_assignments_deadline_all_or_none",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropForeignKey(
            name: "fk_order_mgr_assignments_deadline_policy",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropIndex(
            name: "ix_order_mgr_assignments_deadline_policy",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "flight_deadline_policy_version_id",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "flight_deadline_days",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "initial_flight_deadline_at",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "current_flight_deadline_at",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "deadline_local_date",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropColumn(
            name: "deadline_time_zone_id",
            schema: "survey",
            table: "survey_order_manager_assignments");

        migrationBuilder.DropTable(
            name: "manager_flight_deadline_policies",
            schema: "survey");

        migrationBuilder.Sql("DROP TYPE IF EXISTS system.manager_deadline_overrun_review_status;");
        migrationBuilder.Sql("DROP TYPE IF EXISTS system.manager_deadline_overrun_kind;");
    }
}
