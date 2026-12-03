using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

/// <summary>
/// Adds CUSTOMER_VIOLATION to system.cancellation_decision_kind: Admin cancellations caused by the customer
/// (deposit retained, never refunded) no longer have to be recorded as OPERATIONAL_POSTPONEMENT.
/// </summary>
public partial class V3CancellationCustomerViolation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            "ALTER TYPE system.cancellation_decision_kind ADD VALUE IF NOT EXISTS 'CUSTOMER_VIOLATION';");

    // PostgreSQL cannot drop a label from an enum type. Leaving the unused label in place is harmless
    // for the previous model, but refuse to roll back while decisions still use it.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(
            """
            DO $customer_violation_down$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM survey.survey_cancellation_decisions
                    WHERE decision_kind::text = 'CUSTOMER_VIOLATION')
                THEN
                    RAISE EXCEPTION 'Cannot roll back V3CancellationCustomerViolation: CUSTOMER_VIOLATION decisions exist.';
                END IF;
            END
            $customer_violation_down$;
            """);
}
