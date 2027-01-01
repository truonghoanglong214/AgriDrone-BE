using AgriDrone.Api.Contracts.Missions;
using AgriDrone.Modules.Missions.Application.Features.Processing;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedInfrastructure.Http;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/combo-inference-policy")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
public sealed class V3SystemAdminComboInferencePolicyController(ISender sender) : ControllerBase
{
    /// <summary>Lấy cấu hình comboInferencePolicy hiện hành của model phát hiện bệnh đang active.</summary>
    [HttpGet]
    [ProducesResponseType<ComboInferencePolicyResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IResult> Get(CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetActiveComboInferencePolicyQuery(), cancellationToken);
        return result.ToHttpResult(HttpContext, Results.Ok);
    }

    /// <summary>Cập nhật comboInferencePolicy cho model phát hiện bệnh đang active (yêu cầu tăng PolicyVersion khi đổi tham số).</summary>
    [HttpPost]
    [ProducesResponseType<ComboInferencePolicyResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IResult> Update(
        [FromBody] UpdateComboInferencePolicyRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new UpdateComboInferencePolicyCommand(
                request.PolicyVersion,
                request.Confidence!.Value,
                request.ClusterRadiusMeters!.Value,
                request.BufferMeters!.Value,
                request.MinClusterTrees!.Value,
                request.BoundaryReviewThresholdMeters,
                request.MaxSnapDistanceMeters,
                request.MatchingToleranceMeters,
                request.CrossTrackToleranceMeters,
                request.CameraOffsetMeters,
                request.CameraMountAngleDeg,
                request.TurnAngleThresholdDeg,
                request.RowProgressTolerance,
                request.EnableDirectionalMatching,
                request.PreferTelemetryPosition,
                request.TelemetryTimeOffsetSeconds),
            cancellationToken);

        return result.ToHttpResult(HttpContext, Results.Ok);
    }
}
