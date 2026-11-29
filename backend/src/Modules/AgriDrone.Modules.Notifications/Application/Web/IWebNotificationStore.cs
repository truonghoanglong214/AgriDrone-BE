using System.Text.Json.Serialization;

namespace AgriDrone.Modules.Notifications.Application.Web;

public interface IWebNotificationStore
{
    Task<List<WebNotificationItem>> ListAsync(
        WebNotificationScope scope, int limit, bool unreadOnly, WebNotificationPosition? after,
        CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(WebNotificationScope scope, CancellationToken cancellationToken);

    Task<bool> MarkReadAsync(
        WebNotificationScope scope, Guid id, DateTimeOffset readAt, CancellationToken cancellationToken);

    Task MarkAllReadAsync(WebNotificationScope scope, DateTimeOffset readAt, CancellationToken cancellationToken);
}

public sealed record WebNotificationScope(Guid UserId, Guid? TenantId, bool IsSystemManager, bool IsSystemAdmin);

public readonly record struct WebNotificationPosition(DateTimeOffset CreatedAt, Guid Id);

public sealed record WebNotificationItem(
    Guid Id, string Title, string Message, string? FarmName, DateTime CreatedAt, bool IsRead,
    WebNotificationTarget? Target);

public sealed record WebNotificationTarget(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? OrderId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CaseId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RequestId = null);
