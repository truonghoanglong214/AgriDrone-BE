using System.ComponentModel.DataAnnotations;
using AgriDrone.Api.Contracts.Surveys.V3;
using AgriDrone.Modules.Surveys.Application.Features.Policies.FieldCheckinPolicies;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/field-checkin-policies")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class V3SystemAdminFieldCheckinPoliciesController(ISender sender) : ControllerBase
{
    /// <summary>Ban hành phiên bản chính sách xác minh hiện trường mới (FieldCheckinPolicy).</summary>
    [HttpPost]
    [ProducesResponseType<PublishFieldCheckinPolicyResponse>(StatusCodes.Status201Created)]
    public async Task<IResult> PublishPolicy(
        [FromBody] PublishFieldCheckinPolicyApiRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new PublishFieldCheckinPolicyCommand(
                request.RequireForStartFlight,
                request.ChallengeTtlSeconds,
                request.ChallengeReuseMinRemainingSeconds,
                request.EnforceCapturedAfterChallenge,
                request.MaxCaptureAgeSeconds,
                request.MaxFutureSkewSeconds,
                request.MaxGpsAccuracyMeters,
                request.FarmBufferMeters,
                request.OutOfRangeMode!.Value,
                request.MaxEvidencesPerStagePerAttempt,
                request.MaxFileSizeBytes,
                request.ExpectedLatestVersion,
                request.ReasonCode,
                request.EvidenceReference),
            cancellationToken);

        return result.ToHttpResult(
            HttpContext,
            response => Results.Json(response, statusCode: StatusCodes.Status201Created));
    }

    /// <summary>Liệt kê lịch sử các phiên bản chính sách xác minh hiện trường.</summary>
    [HttpGet]
    [ProducesResponseType<FieldCheckinPolicyItem[]>(StatusCodes.Status200OK)]
    public async Task<IResult> ListPolicies(
        CancellationToken cancellationToken,
        [FromQuery, Range(0, int.MaxValue)] int offset = 0,
        [FromQuery, Range(1, 100)] int limit = 50)
    {
        var response = await sender.Send(
            new GetFieldCheckinPoliciesQuery(offset, limit),
            cancellationToken);
        return Results.Ok(response);
    }

    /// <summary>Lấy chính sách xác minh hiện trường đang hiệu lực.</summary>
    [HttpGet("active")]
    [ProducesResponseType<FieldCheckinPolicyItem>(StatusCodes.Status200OK)]
    public async Task<IResult> GetActivePolicy(CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new GetActiveFieldCheckinPolicyQuery(),
            cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }
}
