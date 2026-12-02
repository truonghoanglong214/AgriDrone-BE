using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Abstractions.Persistence;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.Modules.Farms.Application.Errors;
using AgriDrone.Modules.Farms.Application.Features.Maps.ExistingPlantMatching;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.ReviewMappingCandidate;

internal sealed class ReviewMappingCandidateCommandHandler(
    IMappingCandidateReviewRepository repository,
    IFarmUnitOfWork unitOfWork,
    ISystemManagerAccessService managerAccessService,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    IFarmBaseMapPlantQueries plantQueries,
    IPublishedMapPlantEdits publishedPlantEdits)
    : IRequestHandler<ReviewMappingCandidateCommand, Result<CandidateReviewResponse>>
{
    public async Task<Result<CandidateReviewResponse>> Handle(
        ReviewMappingCandidateCommand command,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<CandidateReviewResponse>(
                AuthenticationError.CurrentUserRequired());
        }

        var access = await managerAccessService.ResolveFarmAccessAsync(
            command.FarmId,
            cancellationToken);

        if (!access.IsAllowed || access.TenantId is not Guid tenantId)
        {
            return Result.Failure<CandidateReviewResponse>(FarmError.NotFound());
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                token => ReviewAsync(command, actorId, tenantId, token), cancellationToken);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            repository.DiscardTrackedChanges();
            return Result.Failure<CandidateReviewResponse>(
                AppError.Validation("MappingCandidate.ReviewFailed", ex.Message));
        }
    }

    private async Task<Result<CandidateReviewResponse>> ReviewAsync(
        ReviewMappingCandidateCommand command,
        Guid actorId,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (!await repository.LockFarmAsync(tenantId, command.FarmId, cancellationToken))
        {
            return Result.Failure<CandidateReviewResponse>(FarmError.NotFound());
        }

        var baseMap = await repository.FindMapAsync(
            tenantId, command.FarmId, command.DraftId, trackChanges: false, cancellationToken);

        if (baseMap?.Status == FarmBaseMapStatus.InternalApproved)
        {
            return Result.Failure<CandidateReviewResponse>(
                AppError.Conflict("FarmBaseMapDraft.AlreadyApproved", "This base map has already been internally approved."));
        }

        var batch = await repository.FindBatchAsync(
            tenantId, command.FarmId, command.DraftId, includeCandidates: false, cancellationToken);

        if (batch is null)
        {
            return Result.Failure<CandidateReviewResponse>(
                AppError.NotFound("MappingCandidateBatch.NotFound", "Mapping candidate batch not found."));
        }

        var candidate = await repository.FindCandidateAsync(batch.Id, command.CandidateId, cancellationToken);

        var now = timeProvider.GetUtcNow();

        if (candidate is null && command.Decision == MappingCandidateReviewDecision.CreateNew)
        {
            var newCandidatePos = command.CorrectedPosition ?? throw new InvalidOperationException("CreateNew requires coordinates.");
            var newCandId = command.CandidateId != Guid.Empty ? command.CandidateId : Guid.NewGuid();
            var newRow = command.CorrectedRowIndex ?? 1;
            var newCol = command.CorrectedColumnIndex ?? 1;
            candidate = MappingCandidate.Create(
                id: Guid.NewGuid(),
                batchId: batch.Id,
                zoneId: null,
                candidateId: newCandId,
                sourceObservationId: Guid.NewGuid(),
                evidenceMediaAssetIds: [],
                originalPosition: newCandidatePos,
                proposedRowIndex: newRow,
                proposedColumnIndex: newCol,
                positionConfidence: 1.0m,
                boundaryClassification: "Inside",
                measuredBoundaryDistanceM: 0m,
                boundaryThresholdM: 0m,
                proposedMatchedPlantId: null,
                matchConfidence: 1.0m,
                createdAt: now,
                treeId: $"manual_{newCandId:N}"[..16]);
            repository.AddCandidate(candidate);
        }
        else if (candidate is null)
        {
            return Result.Failure<CandidateReviewResponse>(
                AppError.NotFound("MappingCandidate.NotFound", $"Mapping candidate {command.CandidateId} not found in this batch."));
        }

        if (batch.Status == MappingCandidateBatchStatus.PendingReview)
        {
            batch.StartReview(actorId, now);
        }

        var isPublished = baseMap is not null && baseMap.Status is FarmBaseMapStatus.Published or FarmBaseMapStatus.Superseded;

        // Nếu là bản đồ đã published và hành động Relocate/Reject yêu cầu matched plant ID:
        Guid? matchedPlantId = command.CorrectedMatchedPlantId ?? candidate.CorrectedMatchedPlantId ?? candidate.ProposedMatchedPlantId;
        if (!matchedPlantId.HasValue && isPublished)
        {
            matchedPlantId = await publishedPlantEdits.FindTargetPlantIdAsync(
                command.FarmId, command.DraftId, candidate, cancellationToken);
        }

        var confirmMatchDistanceOverride = false;
        if (baseMap?.Status == FarmBaseMapStatus.Draft &&
            batch.MappingKind == MappingKind.FollowUpSnapshot &&
            command.Decision == MappingCandidateReviewDecision.MatchExisting &&
            matchedPlantId is Guid targetId)
        {
            var plants = await plantQueries.LoadMatchablePlantsAsync(tenantId, command.FarmId, cancellationToken);
            var target = plants.Find(plant => plant.Id == targetId);
            if (target is null)
            {
                return Result.Failure<CandidateReviewResponse>(
                    AppError.Validation("MappingCandidate.InvalidTarget", "Cây được chọn phải là cây đang hoạt động trong nông trại."));
            }

            var position = command.CorrectedPosition ?? candidate.OriginalPosition;
            var distance = ExistingPlantMatcher.DistanceM(position, target);
            confirmMatchDistanceOverride = distance > batch.MatchingDistanceThresholdM;
            if (confirmMatchDistanceOverride &&
                (command.CorrectedMatchedPlantId != targetId || command.Reason?.Trim().Length is not (>= 1 and <= 1000)))
            {
                return Result.Failure<CandidateReviewResponse>(
                    AppError.Validation(
                        "MappingCandidate.MatchDistanceConfirmationRequired",
                        $"Điểm cách cây {target.PlantCode} {distance:F2} m, vượt ngưỡng {batch.MatchingDistanceThresholdM:F2} m. Nếu đã đối chiếu ảnh và xác nhận đúng cây, chọn cây đó và ghi lý do (tối đa 1.000 ký tự) khi lưu từng điểm."));
            }
        }

        candidate.ApplyReview(
            decision: command.Decision,
            correctedPosition: command.CorrectedPosition,
            correctedRowIndex: command.CorrectedRowIndex,
            correctedColumnIndex: command.CorrectedColumnIndex,
            correctedMatchedPlantId: matchedPlantId,
            reviewerId: actorId,
            reason: command.Reason,
            reviewedAt: now,
            confirmMatchDistanceOverride: confirmMatchDistanceOverride);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Nếu là bản đồ PUBLISHED: cập nhật trực tiếp vào plant.plants và lưu biến động vào plant.plant_change_events
        if (isPublished)
        {
            await publishedPlantEdits.ApplyAsync(
                command,
                candidate,
                actorId,
                matchedPlantId,
                now,
                cancellationToken);
        }

        var response = new CandidateReviewResponse(
            CandidateId: candidate.CandidateId,
            ReviewDecision: candidate.ReviewDecision.ToString(),
            CorrectedLongitude: candidate.CorrectedPosition?.X,
            CorrectedLatitude: candidate.CorrectedPosition?.Y,
            CorrectedRowIndex: candidate.CorrectedRowIndex,
            CorrectedColumnIndex: candidate.CorrectedColumnIndex,
            CorrectedMatchedPlantId: candidate.CorrectedMatchedPlantId,
            Reason: candidate.ReviewReason,
            ReviewedAt: candidate.ReviewedAt ?? now);

        return Result.Success(response);
    }
}
