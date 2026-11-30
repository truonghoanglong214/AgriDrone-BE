namespace AgriDrone.Modules.Notifications.Application.Web;

public interface IRealtimeSessionReader
{
    Task<bool> IsActiveAsync(RealtimeSessionScope scope, CancellationToken cancellationToken);
}

public sealed record RealtimeSessionScope(Guid SessionId, Guid? MembershipId, WebNotificationScope Notifications);
