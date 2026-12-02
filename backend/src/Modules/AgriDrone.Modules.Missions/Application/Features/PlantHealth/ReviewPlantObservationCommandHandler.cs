using System.Text.Json;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-28: Ky thuat vien xem anh crop, bam Confirm hoac Reject tung vet benh.
/// Khi Confirmed: doi review_status = CONFIRMED, cap nhat plant.plants health level sang MODERATE.
/// Khi Rejected: doi review_status = REJECTED, neu cay khong con vet CONFIRMED nao thi hoan lai HEALTHY.
/// </summary>
internal sealed class ReviewPlantObservationCommandHandler(
    ILegacyPlantHealthObservationStore observationStore,
    ILegacyPlantHealthPlantStore plantStore,
    ISystemManagerAccessService managerAccessService,
    ILogger<ReviewPlantObservationCommandHandler> logger)
    : IRequestHandler<ReviewPlantObservationCommand, Result<ReviewPlantObservationResult>>
{
    public async Task<Result<ReviewPlantObservationResult>> Handle(
        ReviewPlantObservationCommand request,
        CancellationToken cancellationToken)
    {
        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<ReviewPlantObservationResult>(
                AppError.Forbidden("ReviewObservation.FarmAccessDenied", "Access denied."));
        }

        // Normalize decision
        var decision = request.Decision.Trim().ToUpperInvariant();
        if (decision is not ("CONFIRMED" or "REJECTED"))
        {
            return Result.Failure<ReviewPlantObservationResult>(
                AppError.Validation("ReviewObservation.InvalidDecision",
                    "Decision must be 'CONFIRMED' or 'REJECTED'."));
        }

        // Lay observation
        var obs = await observationStore.FindForReviewAsync(request.ObservationId, request.FarmId, cancellationToken);

        if (obs is null)
        {
            return Result.Failure<ReviewPlantObservationResult>(
                AppError.NotFound("ReviewObservation.NotFound",
                    $"Observation {request.ObservationId} not found."));
        }

        var requiredReview = await observationStore.GetRequiredOrderReviewAsync(
            request.ObservationId, request.FarmId, cancellationToken);
        if (requiredReview == "V3")
        {
            return Result.Failure<ReviewPlantObservationResult>(AppError.Conflict("PlantHealth.V3ReviewRequired",
                "Review this observation through the survey order's V3 COMBO result review."));
        }

        if (requiredReview == "V4")
        {
            return Result.Failure<ReviewPlantObservationResult>(AppError.Conflict("PlantHealth.V4ReviewRequired",
                "Review this observation through its pending Plant Health result."));
        }

        var dbStatus = decision == "CONFIRMED" ? "CONFIRMED" : "REJECTED";

        var status = decision == "CONFIRMED" ? ObservationReviewStatus.Confirmed : ObservationReviewStatus.Rejected;
        if (obs.ReviewStatus == status)
        {
            return Result.Success(new ReviewPlantObservationResult(
                request.ObservationId,
                dbStatus,
                obs.ResolvedPlantId ?? obs.SuggestedPlantId));
        }

        var now = DateTimeOffset.UtcNow;

        // 1. Cap nhat trang thai observation (enum PostgreSQL: CONFIRMED, REJECTED)
        await observationStore.SetStatusAsync(request.ObservationId, status, now, cancellationToken);

        // 2. Cap nhat condition_detections neu co class benh duoc sua
        if (!string.IsNullOrWhiteSpace(request.CorrectedConditionCode)
            && decision == "CONFIRMED")
        {
            await plantStore.UpdateConditionAsync(request.CorrectedConditionCode.Trim().ToUpperInvariant(), obs.MissionId, obs.SuggestedPlantId, cancellationToken);
        }

        // 3. Cap nhat health level cho cay
        var plantId = obs.ResolvedPlantId ?? obs.SuggestedPlantId;
        if (plantId.HasValue)
        {
            var isDisease = true;
            if (!string.IsNullOrWhiteSpace(obs.MatchingParametersJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(obs.MatchingParametersJson);
                    if (doc.RootElement.TryGetProperty("class_name", out var clsProp))
                    {
                        var clsName = clsProp.GetString();
                        if (clsName != null && clsName.StartsWith("Healthy", StringComparison.OrdinalIgnoreCase))
                        {
                            isDisease = false;
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to parse matching parameters for obs {ObsId}", request.ObservationId);
                }
            }

            if (decision == "CONFIRMED")
            {
                if (isDisease)
                {
                    // Cay duoc xac nhan benh -> cap nhat sang MODERATE
                    await plantStore.UpdatePlantHealthAsync(plantId.Value, request.FarmId, "MODERATE", now, cancellationToken);
                }
                else
                {
                    // Cay xac nhan trai / khoe -> giu HEALTHY
                    await plantStore.UpdatePlantHealthAsync(plantId.Value, request.FarmId, "HEALTHY", now, cancellationToken);
                }
            }
            else // REJECTED
            {
                // Kiem tra cay con vet benh nao (CONFIRMED hoac MATCHED) khac khong
                var hasOtherActiveDisease = await observationStore.HasOtherActiveDiseaseAsync(request.FarmId, plantId.Value, request.ObservationId, cancellationToken);

                if (!hasOtherActiveDisease)
                {
                    // Khong con vet benh nao -> hoan ve HEALTHY
                    await plantStore.UpdatePlantHealthAsync(plantId.Value, request.FarmId, "HEALTHY", now, cancellationToken);
                }
            }
        }

        logger.LogInformation(
            "Observation {ObsId} reviewed: {Decision} by manager, plant={PlantId}",
            request.ObservationId, decision, plantId);

        return Result.Success(new ReviewPlantObservationResult(
            request.ObservationId,
            dbStatus,
            plantId));
    }
}

