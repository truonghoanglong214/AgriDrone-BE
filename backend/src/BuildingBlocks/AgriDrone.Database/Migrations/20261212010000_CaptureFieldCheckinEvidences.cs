using System;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace AgriDrone.Database.Migrations;

public partial class CaptureFieldCheckinEvidences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:system.capture_field_evidence_stage", "PRE_FLIGHT_CHECKIN,POST_FLIGHT,INCIDENT")
            .Annotation("Npgsql:Enum:system.capture_field_evidence_verification_status", "VERIFIED,FLAGGED_OUT_OF_RANGE,REJECTED")
            .Annotation("Npgsql:Enum:system.field_checkin_out_of_range_mode", "STRICT_REJECT,FLAG_FOR_REVIEW");

        migrationBuilder.CreateTable(
            name: "field_checkin_policies",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version_number = table.Column<int>(type: "integer", nullable: false),
                predecessor_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                require_for_start_flight = table.Column<bool>(type: "boolean", nullable: false),
                challenge_ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                challenge_reuse_min_remaining_seconds = table.Column<int>(type: "integer", nullable: false),
                enforce_captured_after_challenge = table.Column<bool>(type: "boolean", nullable: false),
                max_capture_age_seconds = table.Column<int>(type: "integer", nullable: false),
                max_future_skew_seconds = table.Column<int>(type: "integer", nullable: false),
                max_gps_accuracy_meters = table.Column<double>(type: "double precision", nullable: false),
                farm_buffer_meters = table.Column<double>(type: "double precision", nullable: false),
                out_of_range_mode = table.Column<FieldCheckinOutOfRangeMode>(type: "system.field_checkin_out_of_range_mode", nullable: false),
                max_evidences_per_stage_per_attempt = table.Column<int>(type: "integer", nullable: false),
                max_file_size_bytes = table.Column<int>(type: "integer", nullable: false),
                effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                effective_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reason_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                evidence_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_field_checkin_policies", x => x.id);
                table.CheckConstraint(
                    "ck_field_checkin_policies_bounds",
                    "challenge_ttl_seconds BETWEEN 60 AND 1800 AND " +
                    "challenge_reuse_min_remaining_seconds >= 0 AND challenge_reuse_min_remaining_seconds <= challenge_ttl_seconds AND " +
                    "max_capture_age_seconds BETWEEN 30 AND 1800 AND " +
                    "max_future_skew_seconds BETWEEN 0 AND 300 AND " +
                    "max_gps_accuracy_meters >= 5 AND max_gps_accuracy_meters <= 1000 AND " +
                    "farm_buffer_meters >= 10 AND farm_buffer_meters <= 5000 AND " +
                    "max_evidences_per_stage_per_attempt BETWEEN 1 AND 20 AND " +
                    "max_file_size_bytes BETWEEN 524288 AND 10485760");
                table.CheckConstraint(
                    "ck_field_checkin_policies_version",
                    "version_number >= 1");
                table.CheckConstraint(
                    "ck_field_checkin_policies_window",
                    "effective_to IS NULL OR effective_to > effective_from");
                table.ForeignKey(
                    name: "fk_field_checkin_policies_created_by",
                    column: x => x.created_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_field_checkin_policies_predecessor",
                    column: x => x.predecessor_version_id,
                    principalSchema: "survey",
                    principalTable: "field_checkin_policies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_policies_created_by",
            schema: "survey",
            table: "field_checkin_policies",
            column: "created_by");

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_policies_effective",
            schema: "survey",
            table: "field_checkin_policies",
            column: "effective_from",
            descending: [true]);

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_policies_predecessor",
            schema: "survey",
            table: "field_checkin_policies",
            column: "predecessor_version_id");

        migrationBuilder.CreateIndex(
            name: "uq_field_checkin_policies_one_active",
            schema: "survey",
            table: "field_checkin_policies",
            column: "effective_to",
            unique: true,
            filter: "effective_to IS NULL")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "uq_field_checkin_policies_version",
            schema: "survey",
            table: "field_checkin_policies",
            column: "version_number",
            unique: true);

        migrationBuilder.CreateTable(
            name: "capture_field_checkin_challenges",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                policy_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                survey_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                capture_attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                system_manager_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                nonce = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                consumed_evidence_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_capture_field_checkin_challenges", x => x.id);
                table.CheckConstraint(
                    "ck_field_checkin_challenges_window",
                    "expires_at > issued_at");
                table.ForeignKey(
                    name: "fk_field_checkin_challenges_attempt",
                    column: x => x.capture_attempt_id,
                    principalSchema: "survey",
                    principalTable: "capture_attempts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_field_checkin_challenges_manager_profile",
                    column: x => x.system_manager_profile_id,
                    principalSchema: "identity",
                    principalTable: "system_manager_profiles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_field_checkin_challenges_order",
                    column: x => x.survey_order_id,
                    principalSchema: "survey",
                    principalTable: "survey_orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_field_checkin_challenges_policy",
                    column: x => x.policy_version_id,
                    principalSchema: "survey",
                    principalTable: "field_checkin_policies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_challenges_attempt",
            schema: "survey",
            table: "capture_field_checkin_challenges",
            columns: new[] { "capture_attempt_id", "system_manager_profile_id", "expires_at" },
            descending: [false, false, true]);

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_challenges_manager_profile",
            schema: "survey",
            table: "capture_field_checkin_challenges",
            column: "system_manager_profile_id");

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_challenges_order",
            schema: "survey",
            table: "capture_field_checkin_challenges",
            column: "survey_order_id");

        migrationBuilder.CreateIndex(
            name: "ix_field_checkin_challenges_policy",
            schema: "survey",
            table: "capture_field_checkin_challenges",
            column: "policy_version_id");

        migrationBuilder.CreateIndex(
            name: "uq_field_checkin_challenges_nonce",
            schema: "survey",
            table: "capture_field_checkin_challenges",
            column: "nonce",
            unique: true);

        migrationBuilder.CreateTable(
            name: "capture_field_evidences",
            schema: "survey",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                policy_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                survey_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                capture_attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                system_manager_profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                stage = table.Column<CaptureFieldEvidenceStage>(type: "system.capture_field_evidence_stage", nullable: false),
                challenge_id = table.Column<Guid>(type: "uuid", nullable: true),
                minio_object_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                latitude = table.Column<double>(type: "double precision", nullable: false),
                longitude = table.Column<double>(type: "double precision", nullable: false),
                location = table.Column<Point>(type: "geography(Point,4326)", nullable: false),
                horizontal_accuracy_meters = table.Column<double>(type: "double precision", nullable: false),
                distance_to_farm_meters = table.Column<double>(type: "double precision", nullable: false),
                allowed_radius_meters = table.Column<double>(type: "double precision", nullable: false),
                distance_reference_source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                is_mock_location_detected = table.Column<bool>(type: "boolean", nullable: false),
                device_captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                exif_captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                server_received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                client_platform = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                device_model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                verification_status = table.Column<CaptureFieldEvidenceVerificationStatus>(type: "system.capture_field_evidence_verification_status", nullable: false),
                verification_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_capture_field_evidences", x => x.id);
                table.CheckConstraint(
                    "ck_capture_field_evidences_coordinates",
                    "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180");
                table.CheckConstraint(
                    "ck_capture_field_evidences_distance_source",
                    "distance_reference_source IN ('APPROVED_BOUNDARY', 'FARM_POLYGON', 'FARM_CENTER_AREA')");
                table.CheckConstraint(
                    "ck_capture_field_evidences_file_size",
                    "file_size_bytes > 0 AND file_size_bytes <= 10485760");
                table.CheckConstraint(
                    "ck_capture_field_evidences_metrics",
                    "horizontal_accuracy_meters >= 0 AND distance_to_farm_meters >= 0 AND allowed_radius_meters > 0");
                table.CheckConstraint(
                    "ck_capture_field_evidences_platform",
                    "client_platform IN ('ANDROID', 'IOS')");
                table.CheckConstraint(
                    "ck_capture_field_evidences_preflight_challenge",
                    "stage <> 'PRE_FLIGHT_CHECKIN'::system.capture_field_evidence_stage OR challenge_id IS NOT NULL");
                table.ForeignKey(
                    name: "fk_capture_field_evidences_attempt",
                    column: x => x.capture_attempt_id,
                    principalSchema: "survey",
                    principalTable: "capture_attempts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_challenge",
                    column: x => x.challenge_id,
                    principalSchema: "survey",
                    principalTable: "capture_field_checkin_challenges",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_farm",
                    columns: x => new { x.farm_id, x.tenant_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "id", "tenant_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_manager_profile",
                    column: x => x.system_manager_profile_id,
                    principalSchema: "identity",
                    principalTable: "system_manager_profiles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_order",
                    column: x => x.survey_order_id,
                    principalSchema: "survey",
                    principalTable: "survey_orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_policy",
                    column: x => x.policy_version_id,
                    principalSchema: "survey",
                    principalTable: "field_checkin_policies",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_submitted_by",
                    column: x => x.submitted_by,
                    principalSchema: "identity",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_capture_field_evidences_tenant",
                    column: x => x.tenant_id,
                    principalSchema: "identity",
                    principalTable: "tenants",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_attempt_stage",
            schema: "survey",
            table: "capture_field_evidences",
            columns: new[] { "capture_attempt_id", "stage", "created_at" },
            descending: [false, false, true]);

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_challenge",
            schema: "survey",
            table: "capture_field_evidences",
            column: "challenge_id");

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_farm",
            schema: "survey",
            table: "capture_field_evidences",
            columns: new[] { "farm_id", "tenant_id" });

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_manager_profile",
            schema: "survey",
            table: "capture_field_evidences",
            column: "system_manager_profile_id");

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_order",
            schema: "survey",
            table: "capture_field_evidences",
            columns: new[] { "survey_order_id", "created_at" },
            descending: [false, true]);

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_policy",
            schema: "survey",
            table: "capture_field_evidences",
            column: "policy_version_id");

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_submitted_by",
            schema: "survey",
            table: "capture_field_evidences",
            column: "submitted_by");

        migrationBuilder.CreateIndex(
            name: "ix_capture_field_evidences_tenant",
            schema: "survey",
            table: "capture_field_evidences",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "uq_capture_field_evidences_operation",
            schema: "survey",
            table: "capture_field_evidences",
            columns: new[] { "capture_attempt_id", "operation_id" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "capture_field_evidences",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "capture_field_checkin_challenges",
            schema: "survey");

        migrationBuilder.DropTable(
            name: "field_checkin_policies",
            schema: "survey");

        migrationBuilder.Sql("DROP TYPE IF EXISTS system.capture_field_evidence_verification_status;");
        migrationBuilder.Sql("DROP TYPE IF EXISTS system.capture_field_evidence_stage;");
        migrationBuilder.Sql("DROP TYPE IF EXISTS system.field_checkin_out_of_range_mode;");
    }
}
