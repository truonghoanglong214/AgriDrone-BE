using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-30c: Them/xoa cay thanh vien khoi vung benh PROPOSED theo thao tac thu cong.
/// Bump current_membership_version sau moi thay doi.
/// </summary>
internal sealed class UpdateZoneMembershipsCommandHandler(
    ILegacyPlantHealthZoneStore zoneStore,
    ILegacyPlantHealthPlantStore plantStore,
    ISystemManagerAccessService managerAccessService,
    ILogger<UpdateZoneMembershipsCommandHandler> logger)
    : IRequestHandler<UpdateZoneMembershipsCommand, Result<UpdateZoneMembershipsResult>>
{
    public async Task<Result<UpdateZoneMembershipsResult>> Handle(
        UpdateZoneMembershipsCommand request,
        CancellationToken cancellationToken)
    {
        // 1. Auth
        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<UpdateZoneMembershipsResult>(
                AppError.Forbidden("UpdateZoneMemberships.FarmAccessDenied", "Access denied."));
        }

        // 2. Lay zone
        var zone = await zoneStore.FindZoneStatusAsync(request.ZoneId, request.FarmId, cancellationToken);

        if (zone is null)
        {
            return Result.Failure<UpdateZoneMembershipsResult>(
                AppError.NotFound("UpdateZoneMemberships.ZoneNotFound",
                    $"Zone {request.ZoneId} not found for this farm."));
        }

        if (zone.Status != "PROPOSED")
        {
            return Result.Failure<UpdateZoneMembershipsResult>(
                AppError.Conflict("UpdateZoneMemberships.InvalidStatus",
                    $"Zone status is '{zone.Status}'. Only PROPOSED zones can be edited."));
        }

        var addedCount = 0;
        var removedCount = 0;
        var newVersion = zone.CurrentMembershipVersion + 1;

        // 3. Lay danh sach plantId hien tai o version hien tai
        var currentMemberIds = await zoneStore.ListCurrentMemberIdsAsync(
            request.ZoneId, zone.CurrentMembershipVersion, cancellationToken);
        var memberSet = new HashSet<Guid>(currentMemberIds);

        // 4. Xoa cay khoi set (khong dung DELETE SQL vi membership la snapshot bat bien)
        foreach (var plantId in request.RemovePlantIds)
        {
            if (memberSet.Remove(plantId))
            {
                removedCount++;
            }
        }

        // 5. Validate & them cay moi vao set
        foreach (var plantId in request.AddPlantIds)
        {
            // Validate cay thuoc farm va ACTIVE
            var isActivePlant = await plantStore.HasActivePlantAsync(plantId, request.FarmId, cancellationToken);

            if (!isActivePlant)
            {
                return Result.Failure<UpdateZoneMembershipsResult>(
                    AppError.NotFound("UpdateZoneMemberships.PlantNotFound",
                        $"Plant {plantId} not found or inactive in this farm."));
            }

            if (memberSet.Add(plantId))
            {
                addedCount++;
            }
        }

        // 6. Neu co thay doi, insert snapshot moi vao newVersion va bump version tren zone
        if (addedCount > 0 || removedCount > 0)
        {
            foreach (var plantId in memberSet)
            {
                await zoneStore.AddMembershipAsync(
                    request.ZoneId, request.FarmId, plantId, newVersion, 1.0, cancellationToken);
            }

            await zoneStore.ApplyMembershipVersionAsync(request.ZoneId, newVersion, cancellationToken);
        }

        // 7. Tinh tong so cay hien tai trong zone o version moi nhat
        var activeVersion = (addedCount > 0 || removedCount > 0) ? newVersion : zone.CurrentMembershipVersion;
        var totalTrees = await zoneStore.CountMembersAsync(request.ZoneId, activeVersion, cancellationToken);

        logger.LogInformation(
            "Zone {ZoneId} memberships updated: +{Added} -{Removed}, total={Total}",
            request.ZoneId, addedCount, removedCount, totalTrees);

        return Result.Success(new UpdateZoneMembershipsResult(
            request.ZoneId,
            totalTrees,
            addedCount,
            removedCount));
    }
}

