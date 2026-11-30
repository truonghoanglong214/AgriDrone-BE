namespace AgriDrone.Modules.Notifications.Application.Web;

public interface ISurveyRealtimeAccess
{
    Task<bool> CanManagerReadOrderAsync(Guid userId, Guid orderId, Guid farmId, CancellationToken cancellationToken);
}
