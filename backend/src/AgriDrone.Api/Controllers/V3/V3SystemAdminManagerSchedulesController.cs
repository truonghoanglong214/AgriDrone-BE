using System.ComponentModel.DataAnnotations;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/managers")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class V3SystemAdminManagerSchedulesController(
    ISystemManagerScheduleQueries scheduleQueries) : ControllerBase
{
    /// <summary>Bảng điều phối trạng thái Rảnh/Bận, lịch đang giữ và khả năng nhận đơn mới của System Manager.</summary>
    [HttpGet("availability")]
    [ProducesResponseType<PagedResult<ManagerAvailabilityBoardItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IResult> GetAvailabilityBoard(
        [FromQuery, Range(1, int.MaxValue)] int pageNumber = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] SystemManagerAvailabilityStatus? availability = null,
        [FromQuery] bool? onlyAssignable = null,
        [FromQuery] bool? hasOverdueDeadline = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var result = await scheduleQueries.GetManagerAvailabilityBoardAsync(
            new ManagerAvailabilityBoardFilter(availability?.ToString(), onlyAssignable, hasOverdueDeadline, search),
            new PagedRequest(pageNumber, pageSize),
            cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Chi tiết lịch làm việc, đơn đang giữ, lịch sử giải trình quá hạn và 10 đơn hoàn tất gần nhất của 1 System Manager.</summary>
    [HttpGet("{profileId:guid}/schedule")]
    [ProducesResponseType<ManagerScheduleDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IResult> GetManagerSchedule(
        [FromRoute] Guid profileId,
        CancellationToken cancellationToken = default)
    {
        var result = await scheduleQueries.GetManagerScheduleDetailAsync(profileId, cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }
}
