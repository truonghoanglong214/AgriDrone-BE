using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public sealed class NotificationsController(
    WebNotificationInbox inbox, IExecutionContext executionContext, IAuthorizationService authorization)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<WebNotificationPage>(StatusCodes.Status200OK)]
    public Task<IResult> List(
        [FromQuery] int pageSize = 20,
        [FromQuery] bool unreadOnly = false,
        [FromQuery] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        Response.Headers.CacheControl = "private, no-store";
        return InCurrentScopeAsync(async scope =>
        {
            var result = await inbox.ListAsync(scope, pageSize, unreadOnly, cursor, cancellationToken);
            return result.ToHttpResult(HttpContext, page => Results.Ok(page));
        });
    }

    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadNotificationCount>(StatusCodes.Status200OK)]
    public Task<IResult> UnreadCount(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "private, no-store";
        return InCurrentScopeAsync(async scope => Results.Ok(new UnreadNotificationCount(
            await inbox.CountUnreadAsync(scope, cancellationToken))));
    }

    [HttpPatch("{notificationId:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IResult> MarkRead(Guid notificationId, CancellationToken cancellationToken) =>
        InCurrentScopeAsync(async scope =>
        {
            var result = await inbox.MarkReadAsync(scope, notificationId, cancellationToken);
            return result.ToHttpResult(HttpContext, Results.NoContent);
        });

    [HttpPost("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IResult> MarkAllRead(CancellationToken cancellationToken) =>
        InCurrentScopeAsync(async scope =>
        {
            await inbox.MarkAllReadAsync(scope, cancellationToken);
            return Results.NoContent();
        });

    private async Task<IResult> InCurrentScopeAsync(Func<WebNotificationScope, Task<IResult>> action)
    {
        if (executionContext.ActorId is not Guid userId)
        {
            return Results.Unauthorized();
        }

        if (executionContext.TenantId is Guid tenantId)
        {
            var access = await authorization.AuthorizeAsync(User, AccessAuthorizationPolicies.TenantOwner);
            return access.Succeeded
                ? await action(new WebNotificationScope(userId, tenantId, false, false))
                : Results.Forbid();
        }

        var isManager = User.IsInRole(SystemRoleCodes.SystemManager);
        var isAdmin = User.IsInRole(SystemRoleCodes.SystemAdmin);
        return isManager || isAdmin
            ? await action(new WebNotificationScope(userId, null, isManager, isAdmin))
            : Results.Forbid();
    }
}

public sealed record UnreadNotificationCount(int UnreadCount);
