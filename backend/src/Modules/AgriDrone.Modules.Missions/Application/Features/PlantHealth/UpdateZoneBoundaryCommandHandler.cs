using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;
using NetTopologySuite.IO;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-30b: Cap nhat duong bien (polygon) vung benh PROPOSED.
/// Sau khi reshape, tinh lai danh sach cay nam trong polygon moi bang ST_Contains,
/// va ghi snapshot membership moi.
/// </summary>
internal sealed class UpdateZoneBoundaryCommandHandler(
    ILegacyPlantHealthZoneStore zoneStore,
    ILegacyPlantHealthPlantStore plantStore,
    ISystemManagerAccessService managerAccessService,
    ILogger<UpdateZoneBoundaryCommandHandler> logger)
    : IRequestHandler<UpdateZoneBoundaryCommand, Result<UpdateZoneBoundaryResult>>
{
    public async Task<Result<UpdateZoneBoundaryResult>> Handle(
        UpdateZoneBoundaryCommand request,
        CancellationToken cancellationToken)
    {
        // 1. Auth
        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<UpdateZoneBoundaryResult>(
                AppError.Forbidden("UpdateZoneBoundary.FarmAccessDenied", "Access denied."));
        }

        // 2. Lay zone
        var zone = await zoneStore.FindZoneStatusAsync(request.ZoneId, request.FarmId, cancellationToken);

        if (zone is null)
        {
            return Result.Failure<UpdateZoneBoundaryResult>(
                AppError.NotFound("UpdateZoneBoundary.ZoneNotFound",
                    $"Zone {request.ZoneId} not found for this farm."));
        }

        if (zone.Status != "PROPOSED")
        {
            return Result.Failure<UpdateZoneBoundaryResult>(
                AppError.Conflict("UpdateZoneBoundary.InvalidStatus",
                    $"Zone status is '{zone.Status}'. Only PROPOSED zones can be reshaped."));
        }

        // 3. Serialize geometry moi sang WKT
        var wktWriter = new WKTWriter();
        var geometryWkt = wktWriter.Write(request.NewGeometry);
        var newMembershipVersion = zone.CurrentMembershipVersion + 1;

        // 4. UPDATE sang REVIEWED voi reviewed_geometry da duoc cat theo boundary
        await zoneStore.ApplyReshapedBoundaryAsync(request.ZoneId, geometryWkt, newMembershipVersion, cancellationToken);

        // 5. Tim cay nam trong polygon moi bang ST_Contains
        var enclosedPlantIds = await plantStore.ListEnclosedPlantIdsAsync(request.FarmId, geometryWkt, cancellationToken);

        // 6. Insert snapshot memberships moi cho cay trong polygon (khong DELETE vi membership la snapshot bat bien)
        foreach (var plantId in enclosedPlantIds)
        {
            await zoneStore.AddMembershipAsync(
                request.ZoneId, request.FarmId, plantId, newMembershipVersion, 1.0, cancellationToken);
        }

        // 8. Lay GeoJSON cua geometry moi de tra ve frontend
        var geoJson = await zoneStore.FindProposedGeoJsonAsync(request.ZoneId, cancellationToken) ?? "{}";

        logger.LogInformation(
            "Zone {ZoneId} boundary updated for farm {FarmId}. Enclosed trees: {Count}",
            request.ZoneId, request.FarmId, enclosedPlantIds.Count);

        return Result.Success(new UpdateZoneBoundaryResult(
            request.ZoneId,
            geoJson,
            enclosedPlantIds.Count));
    }
}

