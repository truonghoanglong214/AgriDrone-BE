namespace AgriDrone.Database.Migrations;

internal static class SurveyLifecycleNotificationSql
{
    // Projection only. The aggregate or workflow still decides whether each transition is valid.
    internal const string PublishFunctions = """
        CREATE FUNCTION notification.publish_survey_notice(
            kind text, occurrence text, audience text, resource_type text,
            resource_id uuid, tenant uuid, farm_id_value uuid, recipient uuid,
            headline text, body text, occurred_at timestamptz)
        RETURNS void LANGUAGE sql AS $$
            INSERT INTO notification.notifications
                (user_id, tenant_id, farm_id, notification_type, title, message, entity_type, entity_id, created_at,
                 lifecycle_event_key, lifecycle_audience)
            SELECT u.id, tenant, farm_id_value, kind, headline, body, resource_type, resource_id, occurred_at,
                   kind || ':' || occurrence, audience
            FROM identity.users u
            WHERE u.status = 'ACTIVE' AND u.deleted_at IS NULL
                AND (recipient IS NULL OR recipient = u.id)
                AND (
                    (audience = 'OWNER' AND EXISTS (
                        SELECT 1 FROM identity.tenant_memberships tm
                        JOIN identity.tenants t ON t.id = tm.tenant_id
                        WHERE tm.user_id = u.id AND tm.tenant_id = tenant
                        AND tm.role = 'OWNER' AND tm.status = 'ACTIVE'
                        AND t.status = 'ACTIVE' AND t.deleted_at IS NULL))
                    OR (audience IN ('ADMIN', 'MANAGER') AND EXISTS (
                        SELECT 1 FROM identity.user_roles ur JOIN identity.roles r ON r.id = ur.role_id
                        WHERE ur.user_id = u.id AND r.code =
                            CASE WHEN audience = 'ADMIN' THEN 'SYSTEM_ADMIN' ELSE 'SYSTEM_MANAGER' END)))
            ON CONFLICT (lifecycle_event_key, user_id) WHERE lifecycle_event_key IS NOT NULL DO NOTHING;
        $$;

        CREATE FUNCTION notification.survey_order_manager_id(assigned_profile uuid, tenant uuid, farm_id_value uuid)
        RETURNS uuid LANGUAGE sql STABLE AS $$
            SELECT p.user_id
            FROM identity.system_manager_profiles p
            JOIN farm.farms f ON f.id = farm_id_value AND f.tenant_id = tenant
            WHERE f.deleted_at IS NULL AND f.status = 'ACTIVE' AND p.status = 'ACTIVE'
              AND p.id = COALESCE(assigned_profile, (
                  SELECT a.system_manager_profile_id FROM identity.farm_manager_assignments a
                  WHERE a.farm_id = farm_id_value AND a.tenant_id = tenant AND a.ended_at IS NULL));
        $$;

        CREATE FUNCTION notification.publish_order_notice(
            order_key uuid, kind text, occurrence text, audiences text[], headline text, body text, occurred_at timestamptz)
        RETURNS void LANGUAGE plpgsql AS $$
        DECLARE context survey.survey_orders%ROWTYPE;
                audience text;
                manager_user uuid;
        BEGIN
            SELECT * INTO context FROM survey.survey_orders WHERE id = order_key AND scope = 'V3';
            IF NOT FOUND THEN RETURN; END IF;
            FOREACH audience IN ARRAY audiences LOOP
                manager_user := NULL;
                IF audience = 'MANAGER' THEN
                    manager_user := notification.survey_order_manager_id(
                        context.assigned_system_manager_profile_id, context.tenant_id, context.farm_id);
                    IF manager_user IS NULL THEN CONTINUE; END IF;
                END IF;
                PERFORM notification.publish_survey_notice(kind, occurrence, audience, 'SurveyOrder',
                    context.id, context.tenant_id, context.farm_id, manager_user, headline,
                    body || ' Mã đơn: ' || context.order_number || '.', occurred_at);
            END LOOP;
        END;
        $$;
        """;

    internal const string ProjectEvents = """
        CREATE FUNCTION notification.project_survey_lifecycle() RETURNS trigger LANGUAGE plpgsql AS $$
        DECLARE related_order uuid;
                assignment_key uuid;
                request_context survey.survey_requests%ROWTYPE;
        BEGIN
            CASE TG_TABLE_NAME
            WHEN 'request_quote_snapshots' THEN
                SELECT * INTO request_context FROM survey.survey_requests WHERE id = NEW.survey_request_id;
                IF FOUND THEN
                    PERFORM notification.publish_survey_notice('SURVEY_REQUEST_SUBMITTED', request_context.id::text,
                        'ADMIN', 'SurveyRequest', request_context.id, request_context.tenant_id, request_context.farm_id,
                        NULL, 'Có yêu cầu khảo sát mới', 'Mở yêu cầu ' || request_context.request_number || ' để duyệt.',
                        request_context.created_at);
                END IF;

            WHEN 'survey_requests' THEN
                IF NEW.requested_by_user_id IS NOT NULL AND EXISTS (
                    SELECT 1 FROM survey.request_quote_snapshots q WHERE q.survey_request_id = NEW.id) THEN
                    PERFORM notification.publish_survey_notice('SURVEY_REQUEST_REJECTED', NEW.id::text,
                        'OWNER', 'SurveyRequest', NEW.id, NEW.tenant_id, NEW.farm_id,
                        NEW.requested_by_user_id, 'Yêu cầu khảo sát bị từ chối',
                        'Yêu cầu ' || NEW.request_number || ' đã được xử lý.', NEW.updated_at);
                END IF;

            WHEN 'survey_orders' THEN
                IF TG_OP = 'INSERT' THEN
                    IF NEW.survey_request_id IS NOT NULL THEN
                        PERFORM notification.publish_order_notice(NEW.id, 'SURVEY_ORDER_APPROVED', NEW.id::text,
                            ARRAY['OWNER'], 'Yêu cầu khảo sát đã được duyệt', 'Mở đơn để theo dõi tiến độ.', NEW.created_at);
                    END IF;
                    IF NEW.assigned_system_manager_profile_id IS NOT NULL THEN
                        assignment_key := NEW.id;
                    ELSE
                        SELECT a.id INTO assignment_key FROM identity.farm_manager_assignments a
                        WHERE a.farm_id = NEW.farm_id AND a.tenant_id = NEW.tenant_id AND a.ended_at IS NULL;
                    END IF;
                    IF assignment_key IS NOT NULL THEN
                        PERFORM notification.publish_order_notice(NEW.id, 'SURVEY_ORDER_ASSIGNED',
                            NEW.id::text || ':' || assignment_key::text, ARRAY['MANAGER'],
                            'Bạn được giao đơn khảo sát', 'Mở đơn để xem việc cần xử lý.', NEW.created_at);
                    END IF;
                ELSE
                    PERFORM notification.publish_order_notice(NEW.id, 'SURVEY_ORDER_CANCELLED', NEW.id::text,
                        ARRAY['OWNER', 'MANAGER'], 'Đơn khảo sát đã hủy', 'Mở đơn để xem trạng thái.', NEW.updated_at);
                END IF;

            WHEN 'farm_manager_assignments' THEN
                FOR related_order IN SELECT o.id FROM survey.survey_orders o
                    WHERE o.tenant_id = NEW.tenant_id AND o.farm_id = NEW.farm_id AND o.scope = 'V3'
                    AND o.assigned_system_manager_profile_id IS NULL AND o.status NOT IN ('COMPLETED', 'CANCELLED')
                LOOP
                    PERFORM notification.publish_order_notice(related_order, 'SURVEY_ORDER_ASSIGNED',
                        related_order::text || ':' || NEW.id::text, ARRAY['MANAGER'],
                        'Bạn được giao đơn khảo sát', 'Mở đơn để xem việc cần xử lý.', NEW.assigned_at);
                END LOOP;

            WHEN 'survey_appointments' THEN
                IF TG_OP = 'INSERT' THEN
                    PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_APPOINTMENT_PROPOSED', NEW.id::text,
                        ARRAY['OWNER'], 'Có lịch bay cần xác nhận', 'Mở đơn để kiểm tra lịch bay mới.', NEW.created_at);
                ELSE
                    PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_APPOINTMENT_CONFIRMED', NEW.id::text,
                        ARRAY['MANAGER'], 'Owner đã xác nhận lịch bay', 'Mở đơn để xem lịch đã xác nhận.', NEW.confirmed_at);
                END IF;

            WHEN 'audit_logs' THEN
                IF NEW.action = 'REQUEST_CAPTURE_APPOINTMENT_RESCHEDULE' THEN
                    SELECT a.survey_order_id INTO related_order FROM survey.survey_appointments a WHERE a.id = NEW.entity_id;
                    IF FOUND THEN
                        PERFORM notification.publish_order_notice(related_order, 'SURVEY_APPOINTMENT_RESCHEDULE_REQUESTED',
                            NEW.entity_id::text, ARRAY['MANAGER'], 'Owner yêu cầu đổi lịch bay',
                            'Mở đơn để đề xuất lịch thay thế.', NEW.created_at);
                    END IF;
                ELSE
                    SELECT p.survey_order_id INTO related_order FROM survey.survey_payments p WHERE p.id = NEW.entity_id;
                    IF FOUND THEN
                        PERFORM notification.publish_order_notice(related_order, 'SURVEY_FUNDING_RECONCILIATION_REQUIRED',
                            'payment-event:' || NEW.id::text, ARRAY['ADMIN'], 'Đơn cần đối soát thanh toán',
                            'Kiểm tra khoản cần đối soát trong danh sách đơn khảo sát.', NEW.created_at);
                    END IF;
                END IF;

            WHEN 'survey_payments' THEN
                IF NEW.purpose = 'OrderDeposit' THEN
                    PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_DEPOSIT_PAID', NEW.id::text,
                        ARRAY['OWNER', 'MANAGER'], 'Đã ghi nhận thanh toán cọc',
                        'Mở đơn để xem trạng thái thanh toán.', NEW.updated_at);
                ELSE
                    PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_BALANCE_PAID', NEW.id::text,
                        ARRAY['OWNER'], 'Đã ghi nhận thanh toán phần còn lại',
                        'Mở đơn để xem trạng thái quyết toán.', NEW.updated_at);
                END IF;

            WHEN 'capture_attempt_history' THEN
                SELECT a.order_id INTO related_order FROM survey.capture_attempts a WHERE a.id = NEW.capture_attempt_id;
                IF FOUND THEN
                    PERFORM notification.publish_order_notice(related_order, 'SURVEY_REFLIGHT_REQUIRED', NEW.id::text,
                        ARRAY['MANAGER'], 'Cần lên lịch bay lại', 'Mở đơn để xem tình trạng chuyến bay.', NEW.created_at);
                END IF;

            WHEN 'mapping_candidate_batches' THEN
                PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_MAP_READY_FOR_REVIEW', NEW.id::text,
                    ARRAY['MANAGER'], 'Bản đồ khảo sát cần duyệt', 'Mở đơn để xem kết quả bản đồ.', NEW.created_at);

            WHEN 'survey_combo_import_batches' THEN
                PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_ANALYSIS_READY_FOR_REVIEW', NEW.id::text,
                    ARRAY['MANAGER'], 'Kết quả phân tích bệnh cần duyệt',
                    'Mở đơn để xem kết quả phân tích.', NEW.imported_at);

            WHEN 'survey_invoice_revisions' THEN
                PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_INVOICE_PAYMENT_DUE', NEW.id::text,
                    ARRAY['OWNER'], 'Hóa đơn khảo sát cần thanh toán', 'Mở đơn để xem hóa đơn hiện hành.', NEW.finalized_at);

            WHEN 'survey_funding_receipts', 'survey_funding_reversals' THEN
                PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_FUNDING_RECONCILIATION_REQUIRED',
                    TG_TABLE_NAME || ':' || NEW.id::text, ARRAY['ADMIN'], 'Đơn cần đối soát thanh toán',
                    'Kiểm tra khoản cần đối soát trong danh sách đơn khảo sát.', NEW.created_at);

            WHEN 'survey_refund_obligations' THEN
                PERFORM notification.publish_order_notice(NEW.survey_order_id, 'SURVEY_CANCELLATION_REFUNDED', NEW.id::text,
                    ARRAY['OWNER'], 'Đã ghi nhận hoàn tiền do hủy đơn',
                    'Mở đơn để xem trạng thái hoàn tiền.', NEW.completed_at);
            ELSE
                RAISE EXCEPTION 'Unexpected survey notification source: %', TG_TABLE_NAME;
            END CASE;

            RETURN NEW;
        END;
        $$;
        """;

    internal const string CreateTriggers = """
        CREATE TRIGGER web_notice_request_submitted AFTER INSERT ON survey.request_quote_snapshots
            FOR EACH ROW EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_request_rejected AFTER UPDATE OF status ON survey.survey_requests
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'REJECTED')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE CONSTRAINT TRIGGER web_notice_order_created AFTER INSERT ON survey.survey_orders
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW.scope = 'V3')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_order_cancelled AFTER UPDATE OF status ON survey.survey_orders
            FOR EACH ROW WHEN (NEW.scope = 'V3' AND OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'CANCELLED')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE CONSTRAINT TRIGGER web_notice_farm_manager_assigned AFTER INSERT ON identity.farm_manager_assignments
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW.ended_at IS NULL)
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_appointment_proposed AFTER INSERT ON survey.survey_appointments
            FOR EACH ROW WHEN (NEW.purpose = 'CAPTURE' AND NEW.status = 'PROPOSED')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_appointment_confirmed AFTER UPDATE OF status ON survey.survey_appointments
            FOR EACH ROW WHEN (NEW.purpose = 'CAPTURE' AND OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'CONFIRMED'
                AND NEW.confirmed_by_tenant_owner_id IS NOT NULL AND NEW.confirmed_at IS NOT NULL)
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_owner_reschedule AFTER INSERT ON system.audit_logs
            FOR EACH ROW WHEN (NEW.entity_type = 'SurveyAppointment' AND NEW.action = 'REQUEST_CAPTURE_APPOINTMENT_RESCHEDULE')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_payment_event_hold AFTER INSERT ON system.audit_logs
            FOR EACH ROW WHEN (NEW.entity_type = 'SurveyPayment' AND NEW.action = 'PROCESS_SURVEY_PAYMENT_EVENT'
                AND NEW.new_data -> 'transitionApplied' = 'true'::jsonb
                AND NEW.new_data ->> 'disposition' IN ('AMOUNT_OR_CURRENCY_MISMATCH', 'BALANCE_REVERSAL_REQUIRES_RECONCILIATION'))
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_payment_confirmed AFTER UPDATE OF status ON survey.survey_payments
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'PAID' AND NEW.confirmed_at IS NOT NULL
                AND (NEW.purpose = 'OrderDeposit' OR (NEW.purpose = 'FinalBalance' AND NEW.invoice_revision_id IS NOT NULL)))
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_reflight AFTER INSERT ON survey.capture_attempt_history
            FOR EACH ROW WHEN (NEW.to_status IN ('FLIGHT_FAILED', 'REFLIGHT_REQUIRED'))
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_map_ready AFTER INSERT ON farm.mapping_candidate_batches
            FOR EACH ROW WHEN (NEW.status = 'PendingReview')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_combo_ready AFTER INSERT ON survey.survey_combo_import_batches
            FOR EACH ROW WHEN (NEW.status = 'PENDING_REVIEW')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_invoice_due AFTER INSERT ON survey.survey_invoice_revisions
            FOR EACH ROW WHEN (NEW.due_amount > 0 AND NEW.status = 'CURRENT')
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_receipt_hold AFTER INSERT ON survey.survey_funding_receipts
            FOR EACH ROW WHEN (NEW.requires_reconciliation) EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_reversal_hold AFTER INSERT ON survey.survey_funding_reversals
            FOR EACH ROW WHEN (NEW.funding_receipt_id IS NULL) EXECUTE FUNCTION notification.project_survey_lifecycle();
        CREATE TRIGGER web_notice_cancellation_refunded AFTER UPDATE OF status ON survey.survey_refund_obligations
            FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status AND NEW.status = 'COMPLETED'
                AND NEW.origin_kind IN ('CANCELLATION_RETURN', 'SERVICE_FAILURE'))
            EXECUTE FUNCTION notification.project_survey_lifecycle();
        """;

    internal const string DropTriggers = """
        DROP TRIGGER web_notice_cancellation_refunded ON survey.survey_refund_obligations;
        DROP TRIGGER web_notice_reversal_hold ON survey.survey_funding_reversals;
        DROP TRIGGER web_notice_receipt_hold ON survey.survey_funding_receipts;
        DROP TRIGGER web_notice_invoice_due ON survey.survey_invoice_revisions;
        DROP TRIGGER web_notice_combo_ready ON survey.survey_combo_import_batches;
        DROP TRIGGER web_notice_map_ready ON farm.mapping_candidate_batches;
        DROP TRIGGER web_notice_reflight ON survey.capture_attempt_history;
        DROP TRIGGER web_notice_payment_confirmed ON survey.survey_payments;
        DROP TRIGGER web_notice_payment_event_hold ON system.audit_logs;
        DROP TRIGGER web_notice_owner_reschedule ON system.audit_logs;
        DROP TRIGGER web_notice_appointment_confirmed ON survey.survey_appointments;
        DROP TRIGGER web_notice_appointment_proposed ON survey.survey_appointments;
        DROP TRIGGER web_notice_farm_manager_assigned ON identity.farm_manager_assignments;
        DROP TRIGGER web_notice_order_cancelled ON survey.survey_orders;
        DROP TRIGGER web_notice_order_created ON survey.survey_orders;
        DROP TRIGGER web_notice_request_rejected ON survey.survey_requests;
        DROP TRIGGER web_notice_request_submitted ON survey.request_quote_snapshots;
        """;
}
