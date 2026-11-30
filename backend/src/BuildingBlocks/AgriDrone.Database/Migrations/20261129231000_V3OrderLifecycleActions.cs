using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261129231000_V3OrderLifecycleActions")]
public sealed class V3OrderLifecycleActions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE survey.v3_cancellation_requests (
            order_id uuid PRIMARY KEY REFERENCES survey.survey_orders(id),
            request_id uuid NOT NULL,
            requested_by uuid NOT NULL REFERENCES identity.users(id),
            reason_code varchar(64) NOT NULL,
            reason_description varchar(500),
            created_at timestamptz NOT NULL
        );

        CREATE TABLE survey.v3_order_manager_changes (
            order_id uuid NOT NULL REFERENCES survey.survey_orders(id),
            operation_id uuid NOT NULL,
            manager_profile_id uuid NOT NULL REFERENCES identity.system_manager_profiles(id),
            changed_by uuid NOT NULL REFERENCES identity.users(id),
            order_version bigint NOT NULL,
            reason varchar(500) NOT NULL,
            changed_at timestamptz NOT NULL,
            PRIMARY KEY (order_id, operation_id)
        );

        CREATE TABLE survey.v3_cancellation_refund_transfers (
            refund_obligation_id uuid PRIMARY KEY REFERENCES survey.survey_refund_obligations(id),
            operation_id uuid NOT NULL,
            recorded_by uuid NOT NULL REFERENCES identity.users(id),
            transfer_reference varchar(150) NOT NULL,
            amount numeric(18,2) NOT NULL CHECK (amount > 0 AND amount = FLOOR(amount)),
            recorded_at timestamptz NOT NULL
        );
        CREATE UNIQUE INDEX uq_v3_cancellation_refund_transfer_reference
            ON survey.v3_cancellation_refund_transfers(UPPER(transfer_reference));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM survey.v3_cancellation_refund_transfers)
                OR EXISTS (SELECT 1 FROM survey.v3_order_manager_changes)
                OR EXISTS (SELECT 1 FROM survey.v3_cancellation_requests) THEN
                RAISE EXCEPTION 'V3 order action records must be retained.';
            END IF;
        END $$;
        DROP TABLE survey.v3_cancellation_refund_transfers;
        DROP TABLE survey.v3_order_manager_changes;
        DROP TABLE survey.v3_cancellation_requests;
        """);
}
