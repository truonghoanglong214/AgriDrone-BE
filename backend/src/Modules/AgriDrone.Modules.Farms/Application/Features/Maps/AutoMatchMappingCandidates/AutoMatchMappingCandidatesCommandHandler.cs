using AgriDrone.Modules.Farms.Application.Errors;
using AgriDrone.Modules.Farms.Application.Features.Maps.ExistingPlantMatching;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.AutoMatchMappingCandidates;

internal sealed class AutoMatchMappingCandidatesCommandHandler(
    FarmsDbContext dbContext,
    ISystemManagerAccessService managerAccessService,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<AutoMatchMappingCandidatesCommand, Result<AutoMatchSummaryResponse>>
{
    public async Task<Result<AutoMatchSummaryResponse>> Handle(
        AutoMatchMappingCandidatesCommand command,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<AutoMatchSummaryResponse>(AuthenticationError.CurrentUserRequired());
        }

        var access = await managerAccessService.ResolveFarmAccessAsync(command.FarmId, cancellationToken);
        if (!access.IsAllowed || access.TenantId is not Guid tenantId)
        {
            return Result.Failure<AutoMatchSummaryResponse>(FarmError.NotFound());
        }

        return await dbContext.ExecuteInTransactionAsync(
            token => AutoMatchAsync(command, actorId, tenantId, token), cancellationToken);
    }

    private async Task<Result<AutoMatchSummaryResponse>> AutoMatchAsync(
        AutoMatchMappingCandidatesCommand command,
        Guid actorId,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (await dbContext.LockFarmForMappingReviewAsync(tenantId, command.FarmId, cancellationToken) is null)
        {
            return Result.Failure<AutoMatchSummaryResponse>(FarmError.NotFound());
        }

        var draft = await dbContext.FarmBaseMapVersions.SingleOrDefaultAsync(
            m => m.Id == command.DraftId && m.FarmId == command.FarmId && m.TenantId == tenantId,
            cancellationToken);

        if (draft is null)
        {
            return Result.Failure<AutoMatchSummaryResponse>(
                AppError.NotFound("FarmBaseMapDraft.NotFound", "Farm base map draft not found."));
        }

        if (draft.Status == FarmBaseMapStatus.InternalApproved)
        {
            return Result.Failure<AutoMatchSummaryResponse>(
                AppError.Conflict("FarmBaseMapDraft.AlreadyApproved", "This base map has already been internally approved."));
        }

        if (draft.Status != FarmBaseMapStatus.Draft)
        {
            return Result.Failure<AutoMatchSummaryResponse>(
                AppError.Conflict("FarmBaseMapDraft.NotEditable", $"Base map version in status '{draft.Status}' can no longer be reviewed."));
        }

        var batch = await dbContext.MappingCandidateBatches
            .Include(b => b.Candidates)
            .SingleOrDefaultAsync(
                b => b.FarmBaseMapVersionId == command.DraftId && b.FarmId == command.FarmId && b.TenantId == tenantId,
                cancellationToken);

        if (batch is null)
        {
            return Result.Failure<AutoMatchSummaryResponse>(
                AppError.NotFound("MappingCandidateBatch.NotFound", "Mapping candidate batch not found."));
        }

        if (batch.Status is not (MappingCandidateBatchStatus.PendingReview or MappingCandidateBatchStatus.ReviewInProgress))
        {
            return Result.Failure<AutoMatchSummaryResponse>(
                AppError.Conflict("MappingCandidateBatch.NotReviewable", $"Mapping candidate batch in status '{batch.Status}' can no longer be reviewed."));
        }

        var now = timeProvider.GetUtcNow();
        if (batch.Status == MappingCandidateBatchStatus.PendingReview)
        {
            batch.StartReview(actorId, now);
        }

        var existingPlants = await ExistingPlantMatcher.LoadMatchablePlantsAsync(
            dbContext, tenantId, command.FarmId, cancellationToken);

        // Không vượt ngưỡng của lô: bước duyệt nội bộ chặn mọi điểm lệch hơn ngưỡng lô.
        var thresholdM = ExistingPlantMatcher.EffectiveThresholdM(batch.MatchingDistanceThresholdM, command.DistanceThresholdM);

        // Chỉ ghép điểm chưa duyệt. Quyết định người duyệt đã chọn (tạo mới, sửa vị trí, thay thế, loại, ghép) được giữ nguyên;
        // cây cũ đã được các điểm đó giữ thì không ghép cho điểm khác.
        var reservedPlantIds = batch.Candidates
            .Where(ExistingPlantMatcher.HoldsExistingPlant)
            .Select(c => c.CorrectedMatchedPlantId!.Value)
            .ToHashSet();
        var pendingCandidates = batch.Candidates
            .Where(c => c.ReviewDecision == MappingCandidateReviewDecision.Pending)
            .ToList();

        var matches = ExistingPlantMatcher.Assign(
            pendingCandidates, existingPlants, reservedPlantIds, thresholdM, strictDistance: true);

        var matchedItems = new List<AutoMatchedItemDto>();
        foreach (var candidate in pendingCandidates)
        {
            if (!matches.TryGetValue(candidate.CandidateId, out var match))
            {
                continue;
            }

            var plant = match.Plant;
            var reason = match.Method switch
            {
                PlantMatchMethod.Proposed => $"Tự động ghép theo cây BE đề xuất {plant.PlantCode} ({match.DistanceM:F2}m)",
                PlantMatchMethod.PlantCode => $"Tự động ghép theo mã trụ {plant.PlantCode} ({match.DistanceM:F2}m)",
                PlantMatchMethod.Grid => $"Tự động ghép theo hàng {plant.RowIndex} cột {plant.ColumnIndex} ({match.DistanceM:F2}m)",
                _ => $"Tự động ghép theo khoảng cách gần nhất ({match.DistanceM:F2}m)"
            };

            candidate.ApplyReview(
                decision: MappingCandidateReviewDecision.MatchExisting,
                correctedPosition: null,
                correctedRowIndex: plant.RowIndex,
                correctedColumnIndex: plant.ColumnIndex,
                correctedMatchedPlantId: plant.Id,
                reviewerId: actorId,
                reason: reason,
                reviewedAt: now);

            matchedItems.Add(new AutoMatchedItemDto(
                CandidateId: candidate.CandidateId,
                TreeId: candidate.TreeId,
                MatchedPlantId: plant.Id,
                MatchedPlantCode: plant.PlantCode,
                RowIndex: plant.RowIndex,
                ColumnIndex: plant.ColumnIndex,
                DistanceM: match.DistanceM));
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var total = batch.Candidates.Count;
        var matched = batch.Candidates.Count(c => c.ReviewDecision == MappingCandidateReviewDecision.MatchExisting && c.CorrectedMatchedPlantId.HasValue);
        var unmatched = total - matched;

        return Result.Success(new AutoMatchSummaryResponse(
            TotalCandidates: total,
            MatchedCount: matched,
            UnmatchedCount: unmatched,
            MatchedItems: matchedItems));
    }
}
