using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261129230000_SurveyLifecycleNotifications")]
public sealed class SurveyLifecycleNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE notification.notifications
                ADD COLUMN lifecycle_event_key varchar(150),
                ADD COLUMN lifecycle_audience varchar(7),
                ADD CONSTRAINT ck_notification_survey_lifecycle_context CHECK (
                    (lifecycle_event_key IS NULL AND lifecycle_audience IS NULL) OR
                    (lifecycle_event_key IS NOT NULL AND lifecycle_audience IS NOT NULL AND entity_type IS NOT NULL
                    AND entity_id IS NOT NULL AND ((lifecycle_audience = 'ADMIN' AND entity_type = 'SurveyRequest') OR
                    (lifecycle_audience = 'OWNER' AND entity_type = 'SurveyRequest' AND tenant_id IS NOT NULL) OR
                    (lifecycle_audience IN ('OWNER','MANAGER','ADMIN') AND entity_type = 'SurveyOrder'
                    AND tenant_id IS NOT NULL AND farm_id IS NOT NULL))));
            CREATE UNIQUE INDEX uq_notifications_lifecycle_event_recipient
                ON notification.notifications(lifecycle_event_key, user_id) WHERE lifecycle_event_key IS NOT NULL;
            """);
        migrationBuilder.Sql(SurveyLifecycleNotificationSql.PublishFunctions);
        migrationBuilder.Sql(SurveyLifecycleNotificationSql.ProjectEvents);
        migrationBuilder.Sql(SurveyLifecycleNotificationSql.CreateTriggers);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(SurveyLifecycleNotificationSql.DropTriggers);
        migrationBuilder.Sql("""
            DROP FUNCTION notification.project_survey_lifecycle();
            DROP FUNCTION notification.publish_order_notice(uuid, text, text, text[], text, text, timestamptz);
            DROP FUNCTION notification.survey_order_manager_id(uuid, uuid, uuid);
            DROP FUNCTION notification.publish_survey_notice(text, text, text, text, uuid, uuid, uuid, uuid, text, text, timestamptz);
            DROP INDEX notification.uq_notifications_lifecycle_event_recipient;
            ALTER TABLE notification.notifications DROP CONSTRAINT ck_notification_survey_lifecycle_context,
                DROP COLUMN lifecycle_event_key, DROP COLUMN lifecycle_audience;
            """);
    }
}
