using System.Data.Common;
using System.Text.Json;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Notifications.Application.Web;
using Microsoft.AspNetCore.Http.Features;

namespace AgriDrone.Api.Realtime;

public interface IWebNotificationStream
{
    Task<IResult> OpenAsync(HttpContext context, RealtimeSessionScope scope, DateTimeOffset expiresAt);
}

internal sealed class SseStreamWriter(
    SseConnectionRegistry registry,
    IServiceScopeFactory scopes,
    IHostApplicationLifetime hostLifetime,
    TimeProvider clock,
    ILogger<SseStreamWriter> logger) : IWebNotificationStream
{
    private const string Heartbeat = ": heartbeat\n\n";
    private const string NotificationsChanged = "event: notifications.changed\ndata: {}\n\n";
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public async Task<IResult> OpenAsync(HttpContext context, RealtimeSessionScope scope, DateTimeOffset expiresAt)
    {
        var remaining = expiresAt - clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
            return Results.Unauthorized();

        using var expiry = new CancellationTokenSource(remaining, clock);
        using var subscription = registry.TrySubscribe(scope);
        if (subscription is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, expiry.Token, subscription.Closed, hostLifetime.ApplicationStopping);
        var cancellationToken = lifetime.Token;

        try
        {
            // Subscribe before checking the database so a concurrent revocation also cancels this request.
            if (!await CanWriteAsync(scope, change: null, cancellationToken))
                return Results.Unauthorized();

            cancellationToken.ThrowIfCancellationRequested();
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "private, no-store";
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            await SendAsync(context.Response, Heartbeat, cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                var (frame, change) = await WaitForFrameAsync(subscription, cancellationToken);
                if (!await CanWriteAsync(scope, change, cancellationToken))
                    break;

                await SendAsync(context.Response, frame, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
                return expiry.IsCancellationRequested ? Results.Unauthorized() :
                    Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception exception) when (exception is DbException or TimeoutException)
        {
            logger.LogWarning(exception, "Could not verify a notification stream session.");
            if (!context.Response.HasStarted)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Empty;
    }

    private async Task<bool> CanWriteAsync(
        RealtimeSessionScope scope, SurveyRealtimeChange? change, CancellationToken cancellationToken)
    {
        await using var services = scopes.CreateAsyncScope();
        var sessions = services.ServiceProvider.GetRequiredService<IRealtimeSessionReader>();
        if (!await sessions.IsActiveAsync(scope, cancellationToken))
            return false;

        if (scope.Notifications is { IsSystemManager: true, IsSystemAdmin: false } &&
            change is { OrderId: Guid orderId, FarmId: Guid farmId })
        {
            var access = services.ServiceProvider.GetRequiredService<ISurveyRealtimeAccess>();
            return await access.CanManagerReadOrderAsync(scope.Notifications.UserId, orderId, farmId, cancellationToken);
        }

        return true;
    }

    private static async Task<(string Frame, SurveyRealtimeChange? Change)> WaitForFrameAsync(
        SseConnectionRegistry.Subscription subscription, CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(HeartbeatInterval);
        try
        {
            var change = await subscription.ReadAsync(idle.Token);
            return change is null ? (NotificationsChanged, null) :
                ($"event: survey.changed\ndata: {JsonSerializer.Serialize(change, JsonSerializerOptions.Web)}\n\n", change);
        }
        catch (OperationCanceledException) when (idle.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return (Heartbeat, null);
        }
    }

    private static async Task SendAsync(HttpResponse response, string frame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await response.WriteAsync(frame, cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }
}
