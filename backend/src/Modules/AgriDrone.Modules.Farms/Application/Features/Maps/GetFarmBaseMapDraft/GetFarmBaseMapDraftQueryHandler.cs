using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.Modules.Farms.Application.Errors;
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
    private sealed record ExistingPlantRow(
        Guid Id,
        string PlantCode,
        int? RowIndex,
        int? ColumnIndex,
        double Latitude,
        double Longitude);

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
            existingPlants = await dbContext.Database.SqlQueryRaw<ExistingPlantRow>(
                @"SELECT p.id AS ""Id"",
                         p.plant_code AS ""PlantCode"",
                         p.row_index AS ""RowIndex"",
                         p.column_index AS ""ColumnIndex"",
                         ST_Y(p.location::geometry) AS ""Latitude"",
                         ST_X(p.location::geometry) AS ""Longitude""
                  FROM plant.plants p
                  WHERE p.farm_id = {0} AND p.lifecycle_status::text = 'ACTIVE'",
                query.FarmId)
                .ToListAsync(cancellationToken);
        }

        var candidateDtos = candidates.Select(c =>
        {
            var effectiveLat = c.CorrectedPosition?.Y ?? c.OriginalPosition.Y;
            var effectiveLon = c.CorrectedPosition?.X ?? c.OriginalPosition.X;
            var row = c.CorrectedRowIndex ?? c.ProposedRowIndex;
            var col = c.CorrectedColumnIndex ?? c.ProposedColumnIndex;

            ExistingPlantRow? bestMatch = null;
            double? bestDistanceM = null;

            if (existingPlants.Count > 0)
            {
                // Tìm theo PlantCode/TreeId trước
                if (!string.IsNullOrWhiteSpace(c.TreeId))
                {
                    var byCode = existingPlants.FirstOrDefault(p =>
                        string.Equals(p.PlantCode, c.TreeId.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (byCode is not null)
                    {
                        var d = GeodesicSpatialCalculator.CalculateDistanceMeters(
                            byCode.Latitude, byCode.Longitude, effectiveLat, effectiveLon);
                        bestMatch = byCode;
                        bestDistanceM = Math.Round(d, 2);
                    }
                }

                // Nếu chưa khớp hoặc không có mã, tìm theo hàng/cột
                if (bestMatch is null && row.HasValue && col.HasValue)
                {
                    var byGrid = existingPlants.FirstOrDefault(p => p.RowIndex == row && p.ColumnIndex == col);
                    if (byGrid is not null)
                    {
                        var d = GeodesicSpatialCalculator.CalculateDistanceMeters(
                            byGrid.Latitude, byGrid.Longitude, effectiveLat, effectiveLon);
                        bestMatch = byGrid;
                        bestDistanceM = Math.Round(d, 2);
                    }
                }

                // Nếu vẫn chưa có, tìm cây gần nhất theo GNSS
                if (bestMatch is null)
                {
                    ExistingPlantRow? nearest = null;
                    var minD = double.MaxValue;
                    foreach (var p in existingPlants)
                    {
                        var d = GeodesicSpatialCalculator.CalculateDistanceMeters(
                            p.Latitude, p.Longitude, effectiveLat, effectiveLon);
                        if (d < minD)
                        {
                            minD = d;
                            nearest = p;
                        }
                    }

                    if (nearest is not null && minD <= (batch?.MatchingDistanceThresholdM ?? 3.0))
                    {
                        bestMatch = nearest;
                        bestDistanceM = Math.Round(minD, 2);
                    }
                }
            }

            var proposedMatchId = c.ProposedMatchedPlantId ?? bestMatch?.Id;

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
                SuggestedPlantCode: bestMatch?.PlantCode,
                SuggestedDistanceM: bestDistanceM);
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
