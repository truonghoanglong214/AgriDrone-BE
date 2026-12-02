using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-29: Xu ly diem bi danh co PENDING (cay lech toa do > 2.5m hoac ngoai ranh gioi).
///
/// 3 lua chon:
/// - SNAP              -> gan resolved_plant_id & suggested_plant_id sang TargetPlantId da chon, doi status sang MATCHED
/// - CREATE_NEW_PLANT  -> Kiem tra ST_Covers voi ranh gioi trang trai (chan neu nam ngoai), INSERT vao plant.plants vi tri phat hien, doi status sang NEW_PLANT
/// - DISMISS           -> Bac bo False Positive, doi status sang REJECTED
///
/// SAU KHI XU LY: ban do Leaflet load lai dung (xoa co Pending, hien dung cay moi/mau cay).
/// </summary>
internal sealed class ResolveFlaggedObservationCommandHandler(
    ILegacyPlantHealthObservationStore observationStore,
    ILegacyPlantHealthPlantStore plantStore,
    ISystemManagerAccessService managerAccessService,
    ILogger<ResolveFlaggedObservationCommandHandler> logger)
    : IRequestHandler<ResolveFlaggedObservationCommand, Result<ResolveFlaggedObservationResult>>
{
    public async Task<Result<ResolveFlaggedObservationResult>> Handle(
        ResolveFlaggedObservationCommand request,
        CancellationToken cancellationToken)
    {
        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<ResolveFlaggedObservationResult>(
                AppError.Forbidden("ResolveFlagged.FarmAccessDenied", "Access denied."));
        }

        var action = request.Action.Trim().ToUpperInvariant();
        if (action is not ("SNAP" or "CREATE_NEW_PLANT" or "DISMISS"))
        {
            return Result.Failure<ResolveFlaggedObservationResult>(
                AppError.Validation("ResolveFlagged.InvalidAction",
                    "Action must be 'SNAP', 'CREATE_NEW_PLANT', or 'DISMISS'."));
        }

        // Lay observation
        var obs = await observationStore.FindFlaggedAsync(request.ObservationId, request.FarmId, cancellationToken);

        if (obs is null)
        {
            return Result.Failure<ResolveFlaggedObservationResult>(
                AppError.NotFound("ResolveFlagged.NotFound",
                    $"Observation {request.ObservationId} not found."));
        }

        var requiredReview = await observationStore.GetRequiredOrderReviewAsync(
            request.ObservationId, request.FarmId, cancellationToken);
        if (requiredReview == "V3")
        {
            return Result.Failure<ResolveFlaggedObservationResult>(AppError.Conflict("PlantHealth.V3ReviewRequired",
                "Resolve this observation through the survey order's V3 COMBO result review."));
        }

        if (requiredReview == "V4")
        {
            return Result.Failure<ResolveFlaggedObservationResult>(AppError.Conflict("PlantHealth.V4ReviewRequired",
                "Resolve this observation through its pending Plant Health result."));
        }

        if (obs.ReviewStatus != ObservationReviewStatus.Pending)
        {
            return Result.Failure<ResolveFlaggedObservationResult>(
                AppError.Conflict("ResolveFlagged.NotPending",
                    $"Observation status is '{obs.ReviewStatusCode}', only PENDING can be resolved."));
        }

        var now = DateTimeOffset.UtcNow;
        Guid? resolvedPlantId = null;
        Guid? newPlantId = null;
        string? newPlantCode = null;
        string newStatus;

        switch (action)
        {
            case "SNAP":
            {
                // Validate target plant ton tai trong Farm
                if (!request.TargetPlantId.HasValue)
                {
                    return Result.Failure<ResolveFlaggedObservationResult>(
                        AppError.Validation("ResolveFlagged.TargetPlantRequired",
                            "TargetPlantId is required for SNAP action."));
                }

                var targetExists = await plantStore.HasActivePlantAsync(request.TargetPlantId.Value, request.FarmId, cancellationToken);

                if (!targetExists)
                {
                    return Result.Failure<ResolveFlaggedObservationResult>(
                        AppError.NotFound("ResolveFlagged.TargetPlantNotFound",
                            $"Target plant {request.TargetPlantId} not found in farm."));
                }

                resolvedPlantId = request.TargetPlantId.Value;
                newStatus = "MATCHED";

                // Cap nhat observation: gan ca resolved_plant_id va suggested_plant_id de GetFarmPlantHealthMap hien thi dung
                await observationStore.SetResolvedPlantAsync(
                    request.ObservationId, resolvedPlantId.Value, ObservationReviewStatus.Matched, now, cancellationToken);

                // Cap nhat health level cho cay dich sang MODERATE (co benh)
                await plantStore.UpdatePlantHealthAsync(resolvedPlantId.Value, request.FarmId, "MODERATE", now, cancellationToken);

                // Dong bo scan sang MODERATE neu co
                await plantStore.UpdateScanHealthAsync(obs.MissionId, resolvedPlantId.Value, cancellationToken);

                break;
            }

            case "CREATE_NEW_PLANT":
            {
                var newPlantCodeCandidate = string.IsNullOrWhiteSpace(request.NewPlantCode)
                    ? $"P-NEW-{DateTime.UtcNow:MMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}"
                    : request.NewPlantCode.Trim().ToUpperInvariant();

                if (!obs.DetectedLat.HasValue || !obs.DetectedLon.HasValue)
                {
                    return Result.Failure<ResolveFlaggedObservationResult>(
                        AppError.Validation("ResolveFlagged.NoDetectedLocation",
                            "Observation has no detected GPS location to place new plant."));
                }

                // Kiem tra vi tri cay co nam trong ranh gioi trang trai (farm boundary) bang PostGIS ST_Covers
                var isCovered = await plantStore.CheckLatestApprovedBoundaryAsync(
                    obs.DetectedLon.Value, obs.DetectedLat.Value, request.FarmId, cancellationToken);

                if (isCovered == false)
                {
                    return Result.Failure<ResolveFlaggedObservationResult>(
                        AppError.Validation("ResolveFlagged.OutsideBoundary",
                            "Vị trí cây nằm ngoài ranh giới trang trại. Vui lòng chọn DISMISS hoặc cập nhật ranh giới vườn."));
                }

                // Kiem tra code chua ton tai trong farm
                var codeExists = await plantStore.CountActivePlantCodeAsync(request.FarmId, newPlantCodeCandidate, cancellationToken);

                if (codeExists > 0)
                {
                    return Result.Failure<ResolveFlaggedObservationResult>(
                        AppError.Conflict("ResolveFlagged.PlantCodeExists",
                            $"Plant code '{newPlantCodeCandidate}' already exists in this farm."));
                }

                newPlantId = Guid.NewGuid();
                newPlantCode = newPlantCodeCandidate;
                resolvedPlantId = newPlantId;
                newStatus = "NEW_PLANT";

                // Lay health level MODERATE
                var moderateLevelId = await plantStore.FindModerateHealthLevelAsync(cancellationToken);

                // INSERT cay moi vao plant.plants tai vi tri phat hien
                // row_index & column_index la null (unmapped pole khong nam tren grid ban dau)
                await plantStore.AddDetectedPlantAsync(
                    newPlantId.Value, request.FarmId, request.ZoneId, newPlantCode,
                    obs.DetectedLon.Value, obs.DetectedLat.Value, moderateLevelId, now, cancellationToken);

                // Ghi event thay doi vao audit trail
                await plantStore.AddRegistrationEventAsync(request.FarmId, newPlantId.Value, request.ObservationId, request.Reason, now, cancellationToken);

                // Cap nhat observation: gan ca resolved_plant_id va suggested_plant_id
                await observationStore.SetResolvedPlantAsync(
                    request.ObservationId, newPlantId.Value, ObservationReviewStatus.NewPlant, now, cancellationToken);

                // Them plant_scan cho cay moi
                var newScanId = Guid.NewGuid();
                await plantStore.AddDetectedPlantScanAsync(newScanId, request.FarmId, newPlantId.Value, obs.MissionId, now, moderateLevelId, cancellationToken);

                logger.LogInformation(
                    "New plant {PlantId} ({Code}) created from flagged observation {ObsId}",
                    newPlantId, newPlantCode, request.ObservationId);

                break;
            }

            case "DISMISS":
            default:
            {
                newStatus = "REJECTED";

                await observationStore.SetStatusAsync(
                    request.ObservationId, ObservationReviewStatus.Rejected, now, cancellationToken);

                logger.LogInformation(
                    "Flagged observation {ObsId} dismissed (False Positive / Noise)",
                    request.ObservationId);

                break;
            }
        }

        return Result.Success(new ResolveFlaggedObservationResult(
            request.ObservationId,
            action,
            newStatus,
            resolvedPlantId,
            newPlantId,
            newPlantCode));
    }
}

