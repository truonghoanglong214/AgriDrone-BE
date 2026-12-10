using System.ComponentModel.DataAnnotations;
using AgriDrone.Api.Contracts.Surveys.V3;
using AgriDrone.Modules.Surveys.Application.Features.Policies.ManagerFlightDeadlinePolicies;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/manager-flight-deadline-policies")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class V3SystemAdminManagerDeadlinePoliciesController(ISender sender) : ControllerBase
{
    /// <summary>Ban hành chính sách hạn bay mặc định mới cho Manager (theo version).</summary>
    [HttpPost]
    [ProducesResponseType<PublishManagerFlightDeadlinePolicyResponse>(StatusCodes.Status201Created)]
    public async Task<IResult> PublishPolicy(
        [FromBody] PublishManagerFlightDeadlinePolicyApiRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new PublishManagerFlightDeadlinePolicyCommand(
                request.DefaultDeadlineDays,
                request.MinAllowedDeadlineDays,
                request.MaxAllowedDeadlineDays,
                request.AllowPerOrderOverride,
                request.TimeZoneId,
                request.ExpectedLatestVersion,
                request.ReasonCode,
                request.EvidenceReference),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            response => Results.Json(response, statusCode: StatusCodes.Status201Created));
    }

    /// <summary>Liệt kê các phiên bản chính sách hạn bay Manager.</summary>
    [HttpGet]
    [ProducesResponseType<ManagerFlightDeadlinePolicyItem[]>(StatusCodes.Status200OK)]
    public async Task<IResult> ListPolicies(
        CancellationToken cancellationToken,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limit = 50)
    {
        var response = await sender.Send(
            new GetManagerFlightDeadlinePoliciesQuery(offset, limit),
            cancellationToken);
        return Results.Ok(response);
    }

    /// <summary>Lấy chính sách hạn bay Manager đang hiệu lực.</summary>
    [HttpGet("active")]
    [ProducesResponseType<ManagerFlightDeadlinePolicyItem>(StatusCodes.Status200OK)]
    public async Task<IResult> GetActivePolicy(CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetActiveManagerFlightDeadlinePolicyQuery(),
            cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }
}
