using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261130130000_WebNotificationRealtimeSignals")]
public sealed class WebNotificationRealtimeSignals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION notification.signal_web_notification_changed() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('agridrone_notification_changed', NEW.id::text);
            RETURN NULL;
        END;
        $$;

        CREATE TRIGGER web_notification_realtime_insert
            AFTER INSERT ON notification.notifications
            FOR EACH ROW EXECUTE FUNCTION notification.signal_web_notification_changed();

        CREATE TRIGGER web_notification_realtime_read
            AFTER UPDATE OF is_read ON notification.notifications
            FOR EACH ROW WHEN (OLD.is_read IS DISTINCT FROM NEW.is_read)
            EXECUTE FUNCTION notification.signal_web_notification_changed();

        CREATE FUNCTION identity.signal_refresh_session_revoked() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('agridrone_session_revoked', NEW.id::text);
            RETURN NULL;
        END;
        $$;

        CREATE TRIGGER refresh_session_realtime_revoked
            AFTER UPDATE OF revoked_at ON identity.refresh_sessions
            FOR EACH ROW WHEN (OLD.revoked_at IS NULL AND NEW.revoked_at IS NOT NULL)
            EXECUTE FUNCTION identity.signal_refresh_session_revoked();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER refresh_session_realtime_revoked ON identity.refresh_sessions;
        DROP FUNCTION identity.signal_refresh_session_revoked();
        DROP TRIGGER web_notification_realtime_read ON notification.notifications;
        DROP TRIGGER web_notification_realtime_insert ON notification.notifications;
        DROP FUNCTION notification.signal_web_notification_changed();
        """);
}
