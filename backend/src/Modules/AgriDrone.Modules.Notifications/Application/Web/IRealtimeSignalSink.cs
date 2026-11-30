using AgriDrone.IntegrationContracts.Surveys;

namespace AgriDrone.Modules.Notifications.Application.Web;

public interface IRealtimeSignalSink
{
    void SetAvailable(bool available);

    WebNotificationScope[] GetSubscribedScopes(IReadOnlySet<Guid>? userIds = null);

    void NotificationsChanged(WebNotificationScope scope);

    void SessionsRevoked(IReadOnlySet<Guid> sessionIds);

    void SurveyChanged(WebNotificationScope scope, SurveyRealtimeChange change);

    void RefreshManagerStreams(IReadOnlySet<Guid> userIds);
}
