using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgriDrone.Database.Migrations;

public partial class AnchorManagerDeadlineToCapture : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE survey.survey_order_manager_assignments
                DROP CONSTRAINT ck_order_mgr_assignments_deadline_all_or_none,
                ADD COLUMN flight_deadline_start_at timestamptz;

            -- Leave closed assignments and all submitted evidence untouched.
            WITH anchors AS (
                SELECT a.id, a.deadline_time_zone_id AS tz, a.flight_deadline_days AS days,
                       COALESCE(p.proposed_start_at,
                           CASE WHEN o.last_owner_confirmed_capture_start_at <= CURRENT_TIMESTAMP
                               THEN o.last_owner_confirmed_capture_start_at END) AS start_at
                FROM survey.survey_order_manager_assignments a
                JOIN survey.survey_orders o ON o.id = a.survey_order_id
                LEFT JOIN survey.survey_appointments p ON p.survey_order_id = o.id
                    AND p.purpose = 'CAPTURE' AND p.status = 'CONFIRMED'
                    AND p.confirmed_by_tenant_owner_id IS NOT NULL
                WHERE a.status IN ('ASSIGNED', 'ACCEPTED')
                  AND a.flight_deadline_policy_version_id IS NOT NULL
            ), deadlines AS (
                SELECT id, start_at, tz,
                       (((start_at AT TIME ZONE tz)::date + days + 1)::timestamp
                            - interval '1 microsecond') AT TIME ZONE tz AS initial_due
                FROM anchors
            ), effective AS (
                SELECT d.*,
                       CASE WHEN d.start_at IS NOT NULL AND a.current_flight_deadline_at > a.initial_flight_deadline_at
                            THEN GREATEST(d.initial_due, a.current_flight_deadline_at)
                            ELSE d.initial_due END AS current_due
                FROM deadlines d JOIN survey.survey_order_manager_assignments a ON a.id = d.id
            )
            UPDATE survey.survey_order_manager_assignments a
            SET flight_deadline_start_at = e.start_at,
                initial_flight_deadline_at = e.initial_due,
                current_flight_deadline_at = e.current_due,
                deadline_local_date = (e.current_due AT TIME ZONE e.tz)::date
            FROM effective e WHERE a.id = e.id;
            """);
        migrationBuilder.AddCheckConstraint(
            name: "ck_order_mgr_assignments_deadline_all_or_none",
            schema: "survey",
            table: "survey_order_manager_assignments",
            sql: "(flight_deadline_policy_version_id IS NULL AND flight_deadline_days IS NULL AND deadline_time_zone_id IS NULL AND flight_deadline_start_at IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL) OR (flight_deadline_policy_version_id IS NOT NULL AND flight_deadline_days IS NOT NULL AND flight_deadline_days BETWEEN 1 AND 180 AND deadline_time_zone_id IS NOT NULL AND ((flight_deadline_start_at IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL) OR ((flight_deadline_start_at IS NOT NULL OR status NOT IN ('ASSIGNED', 'ACCEPTED')) AND initial_flight_deadline_at IS NOT NULL AND current_flight_deadline_at >= initial_flight_deadline_at AND current_flight_deadline_at IS NOT NULL AND deadline_local_date IS NOT NULL)))");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE survey.survey_order_manager_assignments
                DROP CONSTRAINT ck_order_mgr_assignments_deadline_all_or_none,
                DROP COLUMN flight_deadline_start_at;

            -- Restore the legacy assignment-based date for rows waiting for confirmation.
            UPDATE survey.survey_order_manager_assignments
            SET deadline_local_date = (assigned_at AT TIME ZONE deadline_time_zone_id)::date + flight_deadline_days
            WHERE flight_deadline_policy_version_id IS NOT NULL AND initial_flight_deadline_at IS NULL;

            UPDATE survey.survey_order_manager_assignments
            SET initial_flight_deadline_at = ((deadline_local_date + 1)::timestamp - interval '1 microsecond') AT TIME ZONE deadline_time_zone_id,
                current_flight_deadline_at = ((deadline_local_date + 1)::timestamp - interval '1 microsecond') AT TIME ZONE deadline_time_zone_id
            WHERE flight_deadline_policy_version_id IS NOT NULL AND initial_flight_deadline_at IS NULL;
            """);
        migrationBuilder.AddCheckConstraint(
            name: "ck_order_mgr_assignments_deadline_all_or_none",
            schema: "survey",
            table: "survey_order_manager_assignments",
            sql: "(flight_deadline_policy_version_id IS NULL AND flight_deadline_days IS NULL AND initial_flight_deadline_at IS NULL AND current_flight_deadline_at IS NULL AND deadline_local_date IS NULL AND deadline_time_zone_id IS NULL) OR (flight_deadline_policy_version_id IS NOT NULL AND flight_deadline_days BETWEEN 1 AND 180 AND initial_flight_deadline_at IS NOT NULL AND current_flight_deadline_at IS NOT NULL AND deadline_local_date IS NOT NULL AND deadline_time_zone_id IS NOT NULL)");
    }
}
