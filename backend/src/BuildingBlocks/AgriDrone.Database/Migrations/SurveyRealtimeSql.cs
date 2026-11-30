namespace AgriDrone.Database.Migrations;

internal static class SurveyRealtimeSql
{
    internal const string Create = """
        CREATE FUNCTION notification.signal_survey_realtime() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE event_type text := TG_ARGV[0];
                resource_id uuid;
        BEGIN
            CASE TG_ARGV[1]
                WHEN 'id' THEN resource_id := NEW.id;
                WHEN 'order_id' THEN resource_id := NEW.order_id;
                WHEN 'survey_order_id' THEN resource_id := NEW.survey_order_id;
                WHEN 'survey_request_id' THEN resource_id := NEW.survey_request_id;
                WHEN 'payment_audit' THEN
                    SELECT survey_order_id INTO resource_id FROM survey.survey_payments WHERE id = NEW.entity_id;
            END CASE;
            IF resource_id IS NOT NULL AND (event_type NOT IN ('SURVEY_ORDER', 'SURVEY_PAYMENT', 'SURVEY_RESULT')
                OR EXISTS (SELECT 1 FROM survey.survey_orders WHERE id = resource_id AND scope = 'V3')) THEN
                -- Identical invalidations from different writes in the same transaction coalesce at commit.
                PERFORM pg_notify('agridrone_survey_changed', event_type || ':' || resource_id::text);
            END IF;
            RETURN NULL;
        END;
        $$;

        CREATE FUNCTION notification.signal_survey_manager_reassigned() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE previous_manager uuid;
                current_manager uuid;
        BEGIN
            previous_manager := notification.survey_order_manager_id(
                OLD.assigned_system_manager_profile_id, OLD.tenant_id, OLD.farm_id);
            current_manager := notification.survey_order_manager_id(
                NEW.assigned_system_manager_profile_id, NEW.tenant_id, NEW.farm_id);
            IF previous_manager IS DISTINCT FROM current_manager AND previous_manager IS NOT NULL THEN
                PERFORM pg_notify('agridrone_survey_changed', 'MANAGER_REMOVED:' || NEW.id::text || ':' || previous_manager::text);
            END IF;
            RETURN NULL;
        END;
        $$;

        CREATE TRIGGER survey_sse_request_submitted AFTER INSERT ON survey.request_quote_snapshots
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_REQUEST', 'survey_request_id');
        CREATE TRIGGER survey_sse_request_review AFTER UPDATE OF status ON survey.survey_requests
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_REQUEST', 'id');

        CREATE TRIGGER survey_sse_order_created AFTER INSERT ON survey.survey_orders
            FOR EACH ROW WHEN (NEW.scope = 'V3') EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'id');
        CREATE TRIGGER survey_sse_order_changed
            AFTER UPDATE OF status, assigned_system_manager_profile_id, current_approved_result_revision_id ON survey.survey_orders
            FOR EACH ROW WHEN (NEW.scope = 'V3' AND (
                OLD.status IS DISTINCT FROM NEW.status OR
                OLD.assigned_system_manager_profile_id IS DISTINCT FROM NEW.assigned_system_manager_profile_id OR
                OLD.current_approved_result_revision_id IS DISTINCT FROM NEW.current_approved_result_revision_id))
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'id');
        CREATE TRIGGER survey_sse_order_manager_removed AFTER UPDATE OF assigned_system_manager_profile_id ON survey.survey_orders
            FOR EACH ROW WHEN (NEW.scope = 'V3' AND OLD.assigned_system_manager_profile_id IS DISTINCT FROM NEW.assigned_system_manager_profile_id)
            EXECUTE FUNCTION notification.signal_survey_manager_reassigned();
        CREATE TRIGGER survey_sse_farm_manager_assigned AFTER INSERT ON identity.farm_manager_assignments
            FOR EACH ROW WHEN (NEW.ended_at IS NULL) EXECUTE FUNCTION notification.signal_survey_realtime('FARM_ASSIGNMENT', 'id');
        CREATE TRIGGER survey_sse_farm_manager_ended AFTER UPDATE OF ended_at ON identity.farm_manager_assignments
            FOR EACH ROW WHEN (OLD.ended_at IS NULL AND NEW.ended_at IS NOT NULL)
            EXECUTE FUNCTION notification.signal_survey_realtime('FARM_ASSIGNMENT', 'id');

        CREATE TRIGGER survey_sse_appointment_created AFTER INSERT ON survey.survey_appointments
            FOR EACH ROW WHEN (NEW.purpose IN ('CAPTURE', 'DISEASE_CAPTURE'))
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'survey_order_id');
        CREATE TRIGGER survey_sse_appointment_changed AFTER UPDATE OF status, proposed_start_at, proposed_end_at ON survey.survey_appointments
            FOR EACH ROW WHEN (NEW.purpose IN ('CAPTURE', 'DISEASE_CAPTURE') AND (
                OLD.status IS DISTINCT FROM NEW.status OR OLD.proposed_start_at IS DISTINCT FROM NEW.proposed_start_at OR
                OLD.proposed_end_at IS DISTINCT FROM NEW.proposed_end_at))
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'survey_order_id');
        CREATE TRIGGER survey_sse_attempt_created AFTER INSERT ON survey.capture_attempts
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'order_id');
        CREATE TRIGGER survey_sse_attempt_changed AFTER UPDATE OF status ON survey.capture_attempts
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'order_id');
        CREATE TRIGGER survey_sse_cancellation_requested AFTER INSERT ON survey.v3_cancellation_requests
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'order_id');
        CREATE TRIGGER survey_sse_cancellation_decided AFTER INSERT ON survey.survey_cancellation_decisions
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_ORDER', 'survey_order_id');

        CREATE TRIGGER survey_sse_invoice_revision AFTER INSERT ON survey.survey_invoice_revisions
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_checkout_created AFTER INSERT ON survey.survey_payments
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_checkout_changed AFTER UPDATE OF status, provider_reference ON survey.survey_payments
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status OR OLD.provider_reference IS DISTINCT FROM NEW.provider_reference)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_deposit_changed AFTER UPDATE OF status ON survey.survey_deposit_obligations
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_funding_receipt AFTER INSERT ON survey.survey_funding_receipts
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_funding_reversal AFTER INSERT ON survey.survey_funding_reversals
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_funding_reconciled AFTER INSERT ON survey.survey_funding_reconciliation_decisions
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_payment_callback AFTER INSERT ON system.audit_logs
            FOR EACH ROW WHEN (NEW.entity_type = 'SurveyPayment' AND NEW.action = 'PROCESS_SURVEY_PAYMENT_EVENT'
                AND NEW.new_data -> 'transitionApplied' = 'true'::jsonb)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'payment_audit');
        CREATE TRIGGER survey_sse_refund_obligation_created AFTER INSERT ON survey.survey_refund_obligations
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');
        CREATE TRIGGER survey_sse_refund_obligation_changed AFTER UPDATE OF status ON survey.survey_refund_obligations
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_PAYMENT', 'survey_order_id');

        CREATE TRIGGER survey_sse_result_released AFTER INSERT ON survey.v3_survey_releases
            FOR EACH ROW EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_RESULT', 'survey_order_id');
        CREATE TRIGGER survey_sse_result_withdrawn AFTER UPDATE OF status ON survey.quality_refund_cases
            FOR EACH ROW WHEN (NEW.v3_publication_id IS NOT NULL AND OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'Refunded')
            EXECUTE FUNCTION notification.signal_survey_realtime('SURVEY_RESULT', 'survey_order_id');
        CREATE TRIGGER survey_sse_quality_refund_created AFTER INSERT ON survey.quality_refund_cases
            FOR EACH ROW WHEN (NEW.v3_publication_id IS NOT NULL) EXECUTE FUNCTION notification.signal_survey_realtime('QUALITY_REFUND', 'id');
        CREATE TRIGGER survey_sse_quality_refund_changed AFTER UPDATE OF status, manager_verified_at ON survey.quality_refund_cases
            FOR EACH ROW WHEN (NEW.v3_publication_id IS NOT NULL AND (
                OLD.status IS DISTINCT FROM NEW.status OR OLD.manager_verified_at IS DISTINCT FROM NEW.manager_verified_at))
            EXECUTE FUNCTION notification.signal_survey_realtime('QUALITY_REFUND', 'id');
        """;

    internal const string Drop = """
        DROP TRIGGER survey_sse_quality_refund_changed ON survey.quality_refund_cases;
        DROP TRIGGER survey_sse_quality_refund_created ON survey.quality_refund_cases;
        DROP TRIGGER survey_sse_result_withdrawn ON survey.quality_refund_cases;
        DROP TRIGGER survey_sse_result_released ON survey.v3_survey_releases;
        DROP TRIGGER survey_sse_refund_obligation_changed ON survey.survey_refund_obligations;
        DROP TRIGGER survey_sse_refund_obligation_created ON survey.survey_refund_obligations;
        DROP TRIGGER survey_sse_payment_callback ON system.audit_logs;
        DROP TRIGGER survey_sse_funding_reconciled ON survey.survey_funding_reconciliation_decisions;
        DROP TRIGGER survey_sse_funding_reversal ON survey.survey_funding_reversals;
        DROP TRIGGER survey_sse_funding_receipt ON survey.survey_funding_receipts;
        DROP TRIGGER survey_sse_deposit_changed ON survey.survey_deposit_obligations;
        DROP TRIGGER survey_sse_checkout_changed ON survey.survey_payments;
        DROP TRIGGER survey_sse_checkout_created ON survey.survey_payments;
        DROP TRIGGER survey_sse_invoice_revision ON survey.survey_invoice_revisions;
        DROP TRIGGER survey_sse_cancellation_decided ON survey.survey_cancellation_decisions;
        DROP TRIGGER survey_sse_cancellation_requested ON survey.v3_cancellation_requests;
        DROP TRIGGER survey_sse_attempt_changed ON survey.capture_attempts;
        DROP TRIGGER survey_sse_attempt_created ON survey.capture_attempts;
        DROP TRIGGER survey_sse_appointment_changed ON survey.survey_appointments;
        DROP TRIGGER survey_sse_appointment_created ON survey.survey_appointments;
        DROP TRIGGER survey_sse_farm_manager_ended ON identity.farm_manager_assignments;
        DROP TRIGGER survey_sse_farm_manager_assigned ON identity.farm_manager_assignments;
        DROP TRIGGER survey_sse_order_manager_removed ON survey.survey_orders;
        DROP TRIGGER survey_sse_order_changed ON survey.survey_orders;
        DROP TRIGGER survey_sse_order_created ON survey.survey_orders;
        DROP TRIGGER survey_sse_request_review ON survey.survey_requests;
        DROP TRIGGER survey_sse_request_submitted ON survey.request_quote_snapshots;
        DROP FUNCTION notification.signal_survey_manager_reassigned();
        DROP FUNCTION notification.signal_survey_realtime();
        """;
}
