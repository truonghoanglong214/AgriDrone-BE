using System.Threading.Channels;
using AgriDrone.Database.Surveys;
using AgriDrone.Modules.Notifications.Application.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AgriDrone.Database.Notifications;

internal sealed class PostgresRealtimeListener(
    NpgsqlDataSource dataSource,
    IServiceScopeFactory scopes,
    IRealtimeSignalSink sink,
    ILogger<PostgresRealtimeListener> logger) : BackgroundService
{
    private const string NotificationsChannel = "agridrone_notification_changed";
    private const string SessionsChannel = "agridrone_session_revoked";
    private const string SurveysChannel = "agridrone_survey_changed";
    private const int BatchSize = 256;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(() => delay = TimeSpan.FromSeconds(1), stoppingToken);
                if (!stoppingToken.IsCancellationRequested)
                    logger.LogWarning("PostgreSQL realtime signal queue filled. Clients will reconnect to reload state.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "PostgreSQL realtime listener disconnected. Retrying in {Delay}.", delay);
            }

            await Task.Delay(delay, stoppingToken);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
        }
    }

    private async Task ListenAsync(Action connected, CancellationToken stoppingToken)
    {
        using var cycle = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var queue = Channel.CreateBounded<Signal>(new BoundedChannelOptions(4096)
        {
            SingleReader = true,
            SingleWriter = true
        });

        await using var connection = await dataSource.OpenConnectionAsync(cycle.Token);
        connection.Notification += OnNotification;
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT to_regprocedure('notification.signal_web_notification_changed()') IS NOT NULL
                    AND to_regprocedure('identity.signal_refresh_session_revoked()') IS NOT NULL;
                """;
            if (await command.ExecuteScalarAsync(cycle.Token) is not true)
                throw new InvalidOperationException("The web notification realtime migration has not been applied.");

            command.CommandText = $"LISTEN {NotificationsChannel}; LISTEN {SessionsChannel}; LISTEN {SurveysChannel};";
            await command.ExecuteNonQueryAsync(cycle.Token);
            connected();
            logger.LogInformation("PostgreSQL realtime listener is ready.");
            sink.SetAvailable(true);

            var receive = ReceiveAsync(connection, command, cycle.Token);
            var dispatch = DispatchAsync(queue.Reader, cycle.Token);
            await Task.WhenAny(receive, dispatch);
            sink.SetAvailable(false);
            await cycle.CancelAsync();
            try
            {
                await Task.WhenAll(receive, dispatch);
            }
            catch (OperationCanceledException) when (cycle.IsCancellationRequested)
            {
                // A stopped or saturated listener closes its streams before listening again.
            }
        }
        finally
        {
            sink.SetAvailable(false);
            connection.Notification -= OnNotification;
        }

        void OnNotification(object sender, NpgsqlNotificationEventArgs notification)
        {
            Signal signal;
            if (notification.Channel == SurveysChannel && SurveyRealtimeSignal.TryParse(notification.Payload, out var survey))
                signal = new Signal(Survey: survey);
            else if (notification.Channel is NotificationsChannel or SessionsChannel &&
                     Guid.TryParseExact(notification.Payload, "D", out var id) && id != Guid.Empty)
                signal = new Signal(id, notification.Channel == SessionsChannel);
            else
                return;

            if (!queue.Writer.TryWrite(signal))
                cycle.Cancel();
        }
    }

    private static async Task ReceiveAsync(
        NpgsqlConnection connection, NpgsqlCommand command, CancellationToken cancellationToken)
    {
        command.CommandText = "SELECT 1";
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!await connection.WaitAsync(ProbeInterval, cancellationToken))
                await command.ExecuteScalarAsync(cancellationToken);
        }
    }

    private async Task DispatchAsync(ChannelReader<Signal> reader, CancellationToken cancellationToken)
    {
        while (await reader.WaitToReadAsync(cancellationToken))
        {
            var notificationIds = new HashSet<Guid>();
            var sessionIds = new HashSet<Guid>();
            var surveySignals = new HashSet<SurveyRealtimeSignal>();
            for (var count = 0; count < BatchSize && reader.TryRead(out var signal); count++)
            {
                if (signal.Survey is { } survey)
                    surveySignals.Add(survey);
                else
                    (signal.IsSession ? sessionIds : notificationIds).Add(signal.Id);
            }

            await using var scope = scopes.CreateAsyncScope();
            if (sessionIds.Count > 0)
            {
                var sessions = scope.ServiceProvider.GetRequiredService<RealtimeSessionReader>();
                sink.SessionsRevoked(await sessions.FindRevokedIdsAsync([.. sessionIds], cancellationToken));
            }

            if (surveySignals.Count > 0 && sink.GetSubscribedScopes() is { Length: > 0 } subscribers)
            {
                var surveyAudience = scope.ServiceProvider.GetRequiredService<SurveyRealtimeAudienceReader>();
                var delivery = await surveyAudience.ResolveAsync(surveySignals, subscribers, cancellationToken);
                sink.RefreshManagerStreams(delivery.ManagersToRefresh);
                foreach (var (subscriber, change) in delivery.Changes)
                    sink.SurveyChanged(subscriber, change);
            }

            if (notificationIds.Count == 0)
                continue;

            var store = scope.ServiceProvider.GetRequiredService<WebNotificationStore>();
            Guid[] ids = [.. notificationIds];
            var recipients = await store.FindRecipientsAsync(ids, cancellationToken);
            foreach (var subscriber in sink.GetSubscribedScopes(recipients))
            {
                if (await store.HasVisibleChangesAsync(subscriber, ids, cancellationToken))
                    sink.NotificationsChanged(subscriber);
            }
        }
    }

    private readonly record struct Signal(Guid Id = default, bool IsSession = false, SurveyRealtimeSignal? Survey = null);
}
