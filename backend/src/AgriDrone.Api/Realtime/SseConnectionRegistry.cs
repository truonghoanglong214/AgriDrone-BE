using System.Diagnostics.Metrics;
using System.Threading.Channels;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Notifications.Application.Web;

namespace AgriDrone.Api.Realtime;

internal sealed class SseConnectionRegistry : IRealtimeSignalSink
{
    private readonly object _gate = new();
    private readonly HashSet<Subscription> _subscriptions = [];
    private readonly UpDownCounter<long> _connections;
    private readonly Counter<long> _coalesced;
    private bool _available;

    public SseConnectionRegistry(IMeterFactory meters)
    {
        var meter = meters.Create("AgriDrone.Notifications.Realtime");
        _connections = meter.CreateUpDownCounter<long>("agridrone.realtime.connections");
        _coalesced = meter.CreateCounter<long>("agridrone.realtime.notifications.coalesced");
    }

    public void SetAvailable(bool available)
    {
        lock (_gate)
        {
            if (_available == available)
                return;

            _available = available;
            if (!available)
            {
                foreach (var subscription in _subscriptions)
                    subscription.Close();
            }
        }
    }

    public Subscription? TrySubscribe(RealtimeSessionScope scope)
    {
        lock (_gate)
        {
            if (!_available)
                return null;

            var subscription = new Subscription(this, scope);
            _subscriptions.Add(subscription);
            _connections.Add(1);
            return subscription;
        }
    }

    public WebNotificationScope[] GetSubscribedScopes(IReadOnlySet<Guid>? userIds = null)
    {
        lock (_gate)
        {
            return _subscriptions.Where(subscription => !subscription.Closed.IsCancellationRequested &&
                (userIds == null || userIds.Contains(subscription.Scope.Notifications.UserId)))
                .Select(subscription => subscription.Scope.Notifications).Distinct().ToArray();
        }
    }

    public void NotificationsChanged(WebNotificationScope scope)
    {
        lock (_gate)
        {
            foreach (var subscription in _subscriptions)
            {
                if (subscription.Scope.Notifications == scope && !subscription.Closed.IsCancellationRequested &&
                    !subscription.TryQueueNotification())
                    _coalesced.Add(1);
            }
        }
    }

    public void SurveyChanged(WebNotificationScope scope, SurveyRealtimeChange change)
    {
        lock (_gate)
        {
            foreach (var subscription in _subscriptions)
            {
                if (subscription.Scope.Notifications == scope && !subscription.Closed.IsCancellationRequested)
                    subscription.Queue(change);
            }
        }
    }

    public void RefreshManagerStreams(IReadOnlySet<Guid> userIds)
    {
        if (userIds.Count == 0)
            return;

        lock (_gate)
        {
            foreach (var subscription in _subscriptions)
            {
                var scope = subscription.Scope.Notifications;
                if (scope.IsSystemManager && scope.TenantId == null && userIds.Contains(scope.UserId))
                    subscription.Close();
            }
        }
    }

    public void SessionsRevoked(IReadOnlySet<Guid> sessionIds)
    {
        lock (_gate)
        {
            foreach (var subscription in _subscriptions)
            {
                if (sessionIds.Contains(subscription.Scope.SessionId))
                    subscription.Close();
            }
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            if (_subscriptions.Remove(subscription))
                _connections.Add(-1);
        }
    }

    internal sealed class Subscription(SseConnectionRegistry registry, RealtimeSessionScope scope) : IDisposable
    {
        private readonly CancellationTokenSource _closed = new();
        private int _notificationPending;

        public RealtimeSessionScope Scope { get; } = scope;

        public CancellationToken Closed => _closed.Token;

        private Channel<SurveyRealtimeChange?> Changes { get; } = Channel.CreateBounded<SurveyRealtimeChange?>(new BoundedChannelOptions(64)
        {
            SingleReader = true,
            SingleWriter = true
        });

        public bool TryQueueNotification()
        {
            if (Interlocked.Exchange(ref _notificationPending, 1) != 0)
                return false;

            Queue(null);
            return true;
        }

        public void Queue(SurveyRealtimeChange? change)
        {
            // Reconnecting reloads the current data if this client cannot keep up with the stream.
            if (!Changes.Writer.TryWrite(change))
                Close();
        }

        public async ValueTask<SurveyRealtimeChange?> ReadAsync(CancellationToken cancellationToken)
        {
            var change = await Changes.Reader.ReadAsync(cancellationToken);
            if (change is null)
                Interlocked.Exchange(ref _notificationPending, 0);

            return change;
        }

        public void Close() => _closed.Cancel();

        public void Dispose()
        {
            registry.Remove(this);
            _closed.Dispose();
        }
    }
}
