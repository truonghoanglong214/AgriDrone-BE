using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgriDrone.Database.Migrations;

[DbContext(typeof(AgriDroneSchemaDbContext))]
[Migration("20261129100000_WebNotifications")]
public sealed class WebNotifications : Migration
{
    private const string Schema = "notification";
    private const string Table = "notifications";
    private const string RefundContext = "ck_notification_quality_refund_context";
    private const string UserFeedIndex = "ix_notifications_user_created_id";
    private const string RefundEventIndex = "uq_notifications_quality_refund_event_recipient";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddCheckConstraint(RefundContext, Table,
            "entity_type IS DISTINCT FROM 'QualityRefundCase' OR " +
            "(tenant_id IS NOT NULL AND farm_id IS NOT NULL AND entity_id IS NOT NULL)", schema: Schema);

        migrationBuilder.CreateIndex(UserFeedIndex, Table, ["user_id", "created_at", "id"],
            schema: Schema, descending: [false, true, true]);

        migrationBuilder.CreateIndex(RefundEventIndex, Table, ["notification_type", "entity_id", "user_id"],
            schema: Schema, unique: true, filter: "entity_type = 'QualityRefundCase'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(RefundEventIndex, Table, Schema);
        migrationBuilder.DropIndex(UserFeedIndex, Table, Schema);
        migrationBuilder.DropCheckConstraint(RefundContext, Table, Schema);
    }
}
