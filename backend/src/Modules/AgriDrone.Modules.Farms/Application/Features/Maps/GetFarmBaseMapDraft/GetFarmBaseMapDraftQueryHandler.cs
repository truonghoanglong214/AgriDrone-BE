using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.Modules.Farms.Application.Errors;
using AgriDrone.Modules.Farms.Application.Features.Maps.ExistingPlantMatching;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Domain.Spatial;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.GetFarmBaseMapDraft;

internal sealed class GetFarmBaseMapDraftQueryHandler(
    FarmsDbContext dbContext,
    ISystemManagerAccessService managerAccessService,
    IExecutionContext executionContext,
    ISystemManagerOrderAssignmentQuery orderAssignments)
    : IRequestHandler<GetFarmBaseMapDraftQuery, Result<FarmBaseMapDraftResponse>>
{
    public async Task<Result<FarmBaseMapDraftResponse>> Handle(
        GetFarmBaseMapDraftQuery query,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid)
        {
            return Result.Failure<FarmBaseMapDraftResponse>(
                AuthenticationError.CurrentUserRequired());
        }

        var access = await managerAccessService.ResolveFarmAccessAsync(
            query.FarmId,
            cancellationToken);

        if (!access.IsAllowed || access.TenantId is not Guid tenantId ||
            access.ManagerProfileId is not Guid managerProfileId)
        {
            return Result.Failure<FarmBaseMapDraftResponse>(FarmError.NotFound());
        }

        var queryable = dbContext.FarmBaseMapVersions
            .AsNoTracking()
            .Where(m => m.FarmId == query.FarmId && m.TenantId == tenantId);

        if (query.DraftId.HasValue)
        {
            queryable = queryable.Where(m => m.Id == query.DraftId.Value);
        }
        else
        {
            queryable = queryable.Where(m => m.Status == FarmBaseMapStatus.Draft);

            if (query.SurveyOrderId.HasValue)
            {
                queryable = queryable.Where(m => m.SourceSurveyOrderId == query.SurveyOrderId.Value);
            }
            else
            {
                var visibility = await orderAssignments.GetFarmOrderVisibilityAsync(
                    tenantId, query.FarmId, managerProfileId, cancellationToken);
                if (!visibility.IsPrimaryManager)
                {
                    return Result.Failure<FarmBaseMapDraftResponse>(FarmError.NotFound());
                }

                var excludedOrderIds = visibility.OtherManagerOrderIds;
                if (excludedOrderIds.Count > 0)
                {
                    queryable = queryable.Where(m => !excludedOrderIds.Contains(m.SourceSurveyOrderId));
                }
            }
        }

        var draft = query.DraftId.HasValue
            ? await queryable.SingleOrDefaultAsync(cancellationToken)
            : await queryable.OrderByDescending(m => m.CreatedAt).FirstOrDefaultAsync(cancellationToken);

        if (draft is null)
        {
            return Result.Failure<FarmBaseMapDraftResponse>(
                AppError.NotFound("FarmBaseMapDraft.NotFound", "Farm base map draft not found."));
        }

        var batch = await dbContext.MappingCandidateBatches
            .AsNoTracking()
            .Include(b => b.Candidates)
            .SingleOrDefaultAsync(
                b => b.FarmBaseMapVersionId == draft.Id || (b.FarmId == query.FarmId && b.SurveyOrderId == draft.SourceSurveyOrderId),
                cancellationToken);

        var candidates = batch?.Candidates.ToList() ?? [];

        List<ExistingPlantRow> existingPlants = [];
        if (draft.VersionNumber > 1 || (batch?.MappingKind == MappingKind.FollowUpSnapshot))
        {
            existingPlants = await ExistingPlantMatcher.LoadMatchablePlantsAsync(
                dbContext, tenantId, query.FarmId, cancellationToken);
        }

        // Gợi ý ghép dùng chung luật với auto-match: mỗi cây cũ chỉ gợi ý cho một điểm, bỏ qua cây đã được điểm khác giữ.
        // Điểm đã quyết định gắn với cây cũ thì mô tả đúng cây đó; điểm bị loại không cần gợi ý.
        var plantsById = existingPlants.ToDictionary(p => p.Id);
        var heldPlants = candidates
            .Where(ExistingPlantMatcher.HoldsExistingPlant)
            .ToDictionary(c => c.CandidateId, c => c.CorrectedMatchedPlantId!.Value);
        var suggestions = existingPlants.Count == 0
            ? new Dictionary<Guid, PlantMatch>()
            : ExistingPlantMatcher.Assign(
                candidates.Where(c => !heldPlants.ContainsKey(c.CandidateId) && c.ReviewDecision != MappingCandidateReviewDecision.Reject),
                existingPlants,
                heldPlants.Values.ToHashSet(),
                ExistingPlantMatcher.EffectiveThresholdM(batch?.MatchingDistanceThresholdM ?? 0, null),
                strictDistance: false);

        var candidateDtos = candidates.Select(c =>
        {
            PlantMatch? suggestion = null;
            if (heldPlants.TryGetValue(c.CandidateId, out var heldPlantId))
            {
                if (plantsById.TryGetValue(heldPlantId, out var heldPlant))
                {
                    suggestion = new PlantMatch(heldPlant, Math.Round(ExistingPlantMatcher.DistanceM(c, heldPlant), 2), PlantMatchMethod.Reviewed);
                }
            }
            else
            {
                suggestion = suggestions.GetValueOrDefault(c.CandidateId);
            }

            // proposedMatchedPlantId, suggestedPlantCode và suggestedDistanceM luôn mô tả cùng một cây.
            // Không tìm được cây hợp lệ thì giữ đề xuất gốc (nếu có) và để trống mã/khoảng cách: FE xếp vào nhóm cần kiểm tra.
            var proposedMatchId = suggestion?.Plant.Id ?? c.ProposedMatchedPlantId;

            return new CandidateDto(
                CandidateId: c.CandidateId,
                SourceObservationId: c.SourceObservationId,
                EvidenceMediaAssetIds: c.EvidenceMediaAssetIds,
                Longitude: c.OriginalPosition.X,
                Latitude: c.OriginalPosition.Y,
                ProposedRowIndex: c.ProposedRowIndex,
                ProposedColumnIndex: c.ProposedColumnIndex,
                PositionConfidence: c.PositionConfidence,
                BoundaryClassification: c.BoundaryClassification,
                ReviewDecision: c.ReviewDecision.ToString(),
                CorrectedLongitude: c.CorrectedPosition?.X,
                CorrectedLatitude: c.CorrectedPosition?.Y,
                CorrectedRowIndex: c.CorrectedRowIndex,
                CorrectedColumnIndex: c.CorrectedColumnIndex,
                ProposedMatchedPlantId: proposedMatchId,
                CorrectedMatchedPlantId: c.CorrectedMatchedPlantId,
                ReviewReason: c.ReviewReason,
                ReviewedAt: c.ReviewedAt,
                TreeId: c.TreeId,
                SuggestedPlantCode: suggestion?.Plant.PlantCode,
                SuggestedDistanceM: suggestion?.DistanceM);
        }).ToList();

        var total = candidates.Count;
        var accepted = candidates.Count(c => c.ReviewDecision is MappingCandidateReviewDecision.CreateNew or MappingCandidateReviewDecision.MatchExisting);
        var rejected = candidates.Count(c => c.ReviewDecision == MappingCandidateReviewDecision.Reject);
        var relocated = candidates.Count(c => c.ReviewDecision == MappingCandidateReviewDecision.Relocate);
        var replaced = candidates.Count(c => c.ReviewDecision == MappingCandidateReviewDecision.Replace);
        var pending = candidates.Count(c => c.ReviewDecision == MappingCandidateReviewDecision.Pending);

        var response = new FarmBaseMapDraftResponse(
            DraftId: draft.Id,
            FarmId: draft.FarmId,
            VersionNumber: draft.VersionNumber,
            Status: draft.Status.ToString(),
            SourceSurveyOrderId: draft.SourceSurveyOrderId,
            SourceMissionId: draft.SourceMissionId,
            FarmBoundaryVersionId: draft.FarmBoundaryVersionId,
            HandoffId: draft.HandoffId,
            BatchId: batch?.Id,
            BatchStatus: batch?.Status.ToString(),
            JobId: batch?.JobId,
            ModelVersion: batch?.ModelVersion,
            AlgorithmVersion: batch?.AlgorithmVersion,
            ProducedAt: batch?.ProducedAt,
            TotalCandidates: total,
            PendingCount: pending,
            AcceptedCount: accepted,
            RejectedCount: rejected,
            RelocatedCount: relocated,
            ReplacedCount: replaced,
            GridBearingDeg: batch?.GridBearingDeg ?? draft.GridBearingDeg,
            RowSpacingM: batch?.RowSpacingM ?? draft.RowSpacingM,
            PlantSpacingM: batch?.PlantSpacingM ?? draft.PlantSpacingM,
            Candidates: candidateDtos);

        return Result.Success(response);
    }
}
