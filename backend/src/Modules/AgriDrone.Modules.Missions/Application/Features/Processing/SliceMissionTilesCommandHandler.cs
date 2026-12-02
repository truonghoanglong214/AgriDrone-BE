using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Missions;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class SliceMissionTilesCommandHandler(
    IDroneMissionRepository missions,
    IMissionImageJobTransaction jobTransaction,
    IMissionImageJobStore jobs,
    ISystemManagerAccessService managerAccess,
    TimeProvider clock)
    : IRequestHandler<SliceMissionTilesCommand, Result<MissionTilingJobResponse>>,
      IRequestHandler<GetMissionTilingJobQuery, Result<MissionTilingJobResponse>>
{
    public async Task<Result<MissionTilingJobResponse>> Handle(
        SliceMissionTilesCommand request, CancellationToken token)
    {
        if (!await CanAccessAsync(request.TenantId, request.FarmId, token))
            return Denied();

        if ((!request.DualScale && (request.TileSize is < 1 or > 4096 || request.Overlap < 0 ||
                                    request.Overlap >= request.TileSize)) ||
            request.PolygonGeoJson is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null) })
            return Result.Failure<MissionTilingJobResponse>(
                AppError.Validation("Tiling.InvalidInput", "Provide a GeoJSON object and a valid tile size and overlap."));

        if (await missions.GetByIdAsync(request.MissionId, request.TenantId, request.FarmId, token) is null)
            return Result.Failure<MissionTilingJobResponse>(MissionError.NotFound(request.MissionId));

        return await jobTransaction.ExecuteInMissionLockAsync(
            request.TenantId,
            request.FarmId,
            request.MissionId,
            async ct =>
            {
                var requestedKey = string.IsNullOrWhiteSpace(request.TifStorageKey) ? null : request.TifStorageKey;
                var source = await jobTransaction.FindLatestProcessedGeoTiffAsync(
                    request.TenantId, request.FarmId, request.MissionId, requestedKey, ct);
                var defaultKey = $"tenants/{request.TenantId:D}/media/{request.MissionId:D}/orthophoto.tif";
                if (source is null && requestedKey is not null && requestedKey != defaultKey)
                    return Result.Failure<MissionTilingJobResponse>(
                        AppError.Validation("Tiling.InvalidSource", "Select a GeoTIFF that belongs to this mission."));

                var input = JsonSerializer.Serialize(new MissionTilingInput(
                    source?.StorageKey ?? defaultKey, source?.Checksum,
                    request.DualScale ? 640 : request.TileSize, request.DualScale ? 64 : request.Overlap,
                    request.DualScale, request.PolygonGeoJson));

                var active = await jobs.FindActiveAsync(request.MissionId, MissionImageJobKinds.Tiling, ct);
                if (active is not null)
                {
                    if (!await jobs.MatchesAsync(active.Id, input, ct))
                        return Result.Failure<MissionTilingJobResponse>(
                            AppError.Conflict("Tiling.JobAlreadyActive", "Wait for the current tiling job before changing its inputs."));

                    return Result.Success(active.ToResponse());
                }

                var id = Guid.CreateVersion7();
                var now = clock.GetUtcNow();
                await jobs.InsertAsync(id, request.TenantId, request.FarmId, request.MissionId, MissionImageJobKinds.Tiling, input, now, ct);
                return Result.Success(new MissionTilingJobResponse(id, request.MissionId, "QUEUED", now, null, null,
                    request.PolygonGeoJson, null, null));
            },
            token);
    }

    public async Task<Result<MissionTilingJobResponse>> Handle(GetMissionTilingJobQuery request, CancellationToken token)
    {
        if (!await CanAccessAsync(request.TenantId, request.FarmId, token))
            return Denied();
        var job = await jobs.FindAsync(request.TenantId, request.FarmId, request.MissionId, MissionImageJobKinds.Tiling, request.JobId, token);
        return job is null
            ? Result.Failure<MissionTilingJobResponse>(AppError.NotFound("Tiling.JobNotFound", "Tiling job was not found."))
            : Result.Success(job.ToResponse());
    }

    private async Task<bool> CanAccessAsync(Guid tenantId, Guid farmId, CancellationToken token)
    {
        var access = await managerAccess.ResolveFarmAccessAsync(farmId, token);
        return access.IsAllowed && access.TenantId == tenantId && access.FarmId == farmId;
    }

    private static Result<MissionTilingJobResponse> Denied() =>
        Result.Failure<MissionTilingJobResponse>(AppError.Forbidden("Tiling.FarmAccessDenied", "The manager is not assigned to this farm."));
}
