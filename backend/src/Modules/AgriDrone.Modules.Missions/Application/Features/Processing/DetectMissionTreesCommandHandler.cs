using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class DetectMissionTreesCommandHandler(
    IMissionImageJobTransaction jobTransaction,
    IMissionImageJobStore jobs,
    ISystemManagerAccessService managerAccess,
    TimeProvider clock)
    : IRequestHandler<DetectMissionTreesCommand, Result<MissionYoloJobResponse>>,
      IRequestHandler<GetMissionYoloJobQuery, Result<MissionYoloJobResponse>>
{
    public async Task<Result<MissionYoloJobResponse>> Handle(DetectMissionTreesCommand request, CancellationToken token)
    {
        if (!await CanAccessAsync(request.TenantId, request.FarmId, token))
            return Denied();

        if (!double.IsFinite(request.ConfidenceThreshold) || request.ConfidenceThreshold is < 0 or > 1 ||
            !double.IsFinite(request.RowSpacing) || request.RowSpacing <= 0 ||
            !double.IsFinite(request.ColSpacing) || request.ColSpacing <= 0 ||
            request.PolygonGeoJson is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null) })
            return Result.Failure<MissionYoloJobResponse>(
                AppError.Validation("Yolo.InvalidInput", "Provide valid confidence, spacing and GeoJSON."));

        return await jobTransaction.ExecuteInMissionLockAsync(
            request.TenantId,
            request.FarmId,
            request.MissionId,
            async ct =>
            {
                var tiling = (await jobs.FindAsync(request.TenantId, request.FarmId, request.MissionId,
                    MissionImageJobKinds.Tiling, request.TilingJobId, ct))?.ToResponse();
                if (tiling is null && request.TilingJobId.HasValue)
                    return Result.Failure<MissionYoloJobResponse>(
                        AppError.NotFound("Tiling.JobNotFound", "The selected tiling job was not found."));

                if (tiling is not { Status: "COMPLETED", Result.ManifestStorageKey: { } manifest, Result.TotalTiles: > 0 })
                    return Result.Failure<MissionYoloJobResponse>(
                        AppError.Conflict("Tiling.JobNotCompleted", "Select a tiling job that has completed successfully."));

                var input = JsonSerializer.Serialize(new MissionYoloInput(
                    tiling.JobId, manifest, tiling.Result.TotalTiles, request.ConfidenceThreshold, request.RowSpacing,
                    request.ColSpacing, request.AnchorLat, request.AnchorLon, request.CustomAngleDeg,
                    request.PolygonGeoJson ?? tiling.PolygonGeoJson));
                var active = await jobs.FindActiveAsync(request.MissionId, MissionImageJobKinds.Yolo, ct);
                if (active is not null)
                {
                    if (!await jobs.MatchesAsync(active.Id, input, ct))
                        return Result.Failure<MissionYoloJobResponse>(
                            AppError.Conflict("Yolo.JobAlreadyActive", "Wait for the current YOLO job before changing its inputs."));

                    return Result.Success(active.ToYoloResponse());
                }

                var id = Guid.CreateVersion7();
                var now = clock.GetUtcNow();
                await jobs.InsertAsync(id, request.TenantId, request.FarmId, request.MissionId, MissionImageJobKinds.Yolo,
                    input, now, ct);
                return Result.Success(new MissionYoloJobResponse(
                    id, request.MissionId, tiling.JobId, "QUEUED", now, null, null, null, null));
            },
            token);
    }

    public async Task<Result<MissionYoloJobResponse>> Handle(GetMissionYoloJobQuery request, CancellationToken token)
    {
        if (!await CanAccessAsync(request.TenantId, request.FarmId, token))
            return Denied();

        var job = await jobs.FindAsync(request.TenantId, request.FarmId, request.MissionId,
            MissionImageJobKinds.Yolo, request.JobId, token);
        return job is null
            ? Result.Failure<MissionYoloJobResponse>(AppError.NotFound("Yolo.JobNotFound", "YOLO job was not found."))
            : Result.Success(job.ToYoloResponse());
    }

    private async Task<bool> CanAccessAsync(Guid tenantId, Guid farmId, CancellationToken token)
    {
        var access = await managerAccess.ResolveFarmAccessAsync(farmId, token);
        return access.IsAllowed && access.TenantId == tenantId && access.FarmId == farmId;
    }

    private static Result<MissionYoloJobResponse> Denied() =>
        Result.Failure<MissionYoloJobResponse>(AppError.Forbidden(
            "Yolo.FarmAccessDenied", "The manager is not assigned to this farm."));
}
