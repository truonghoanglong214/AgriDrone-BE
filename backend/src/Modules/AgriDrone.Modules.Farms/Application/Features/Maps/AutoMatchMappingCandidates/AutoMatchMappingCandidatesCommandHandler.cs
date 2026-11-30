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

namespace AgriDrone.Modules.Farms.Application.Features.Maps.AutoMatchMappingCandidates;

internal sealed class AutoMatchMappingCandidatesCommandHandler(
    FarmsDbContext dbContext,
    ISystemManagerAccessService managerAccessService,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<AutoMatchMappingCandidatesCommand, Result<AutoMatchSummaryResponse>>
{
    private sealed record ExistingPlantRow(
        Guid Id,
        string PlantCode,
        int? RowIndex,
        int? ColumnIndex,
        double Latitude,
        double Longitude);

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

        var now = timeProvider.GetUtcNow();
        if (batch.Status == MappingCandidateBatchStatus.PendingReview)
        {
            batch.StartReview(actorId, now);
        }

        var existingPlants = await dbContext.Database.SqlQueryRaw<ExistingPlantRow>(
            @"SELECT p.id AS ""Id"",
                     p.plant_code AS ""PlantCode"",
                     p.row_index AS ""RowIndex"",
                     p.column_index AS ""ColumnIndex"",
                     ST_Y(p.location::geometry) AS ""Latitude"",
                     ST_X(p.location::geometry) AS ""Longitude""
              FROM plant.plants p
              WHERE p.farm_id = {0} AND p.lifecycle_status::text = 'ACTIVE'",
            command.FarmId)
            .ToListAsync(cancellationToken);

        var thresholdM = command.DistanceThresholdM ?? batch.MatchingDistanceThresholdM;
        if (thresholdM <= 0) thresholdM = 1.5;

        var candidatesToMatch = batch.Candidates
            .Where(c => c.ReviewDecision != MappingCandidateReviewDecision.Reject)
            .ToList();

        var matchedItems = new List<AutoMatchedItemDto>();
        var usedPlantIds = new HashSet<Guid>();

        // Lấy các matched plant đã được gán thủ công trước đó (nếu có) để tránh collision
        foreach (var c in batch.Candidates)
        {
            if (c.ReviewDecision is MappingCandidateReviewDecision.MatchExisting or MappingCandidateReviewDecision.Relocate
                && c.CorrectedMatchedPlantId.HasValue)
            {
                usedPlantIds.Add(c.CorrectedMatchedPlantId.Value);
            }
        }

        // Bước 1: Ưu tiên ghép trùng PlantCode / TreeId
        foreach (var candidate in candidatesToMatch)
        {
            if (candidate.ReviewDecision == MappingCandidateReviewDecision.MatchExisting && candidate.CorrectedMatchedPlantId.HasValue)
            {
                continue; // Đã match
            }

            var effLat = candidate.CorrectedPosition?.Y ?? candidate.OriginalPosition.Y;
            var effLon = candidate.CorrectedPosition?.X ?? candidate.OriginalPosition.X;

            if (!string.IsNullOrWhiteSpace(candidate.TreeId))
            {
                var candidateTreeCode = candidate.TreeId.Trim();
                var plantMatch = existingPlants.FirstOrDefault(p =>
                    !usedPlantIds.Contains(p.Id) &&
                    string.Equals(p.PlantCode, candidateTreeCode, StringComparison.OrdinalIgnoreCase));

                if (plantMatch is not null)
                {
                    var dist = GeodesicSpatialCalculator.CalculateDistanceMeters(
                        plantMatch.Latitude, plantMatch.Longitude, effLat, effLon);

                    if (dist <= thresholdM)
                    {
                        usedPlantIds.Add(plantMatch.Id);
                        candidate.ApplyReview(
                            decision: MappingCandidateReviewDecision.MatchExisting,
                            correctedPosition: null,
                            correctedRowIndex: plantMatch.RowIndex,
                            correctedColumnIndex: plantMatch.ColumnIndex,
                            correctedMatchedPlantId: plantMatch.Id,
                            reviewerId: actorId,
                            reason: $"Tự động ghép theo mã trụ {plantMatch.PlantCode} ({dist:F2}m)",
                            reviewedAt: now);

                        matchedItems.Add(new AutoMatchedItemDto(
                            CandidateId: candidate.CandidateId,
                            TreeId: candidate.TreeId,
                            MatchedPlantId: plantMatch.Id,
                            MatchedPlantCode: plantMatch.PlantCode,
                            RowIndex: plantMatch.RowIndex,
                            ColumnIndex: plantMatch.ColumnIndex,
                            DistanceM: Math.Round(dist, 2)));
                    }
                }
            }
        }

        // Bước 2: Ghép theo hàng / cột (Grid Index) trong ngưỡng khoảng cách
        foreach (var candidate in candidatesToMatch)
        {
            if (candidate.ReviewDecision == MappingCandidateReviewDecision.MatchExisting && candidate.CorrectedMatchedPlantId.HasValue)
            {
                continue;
            }

            var effLat = candidate.CorrectedPosition?.Y ?? candidate.OriginalPosition.Y;
            var effLon = candidate.CorrectedPosition?.X ?? candidate.OriginalPosition.X;
            var row = candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex;
            var col = candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex;

            if (row.HasValue && col.HasValue)
            {
                var plantMatch = existingPlants.FirstOrDefault(p =>
                    !usedPlantIds.Contains(p.Id) &&
                    p.RowIndex == row.Value && p.ColumnIndex == col.Value);

                if (plantMatch is not null)
                {
                    var dist = GeodesicSpatialCalculator.CalculateDistanceMeters(
                        plantMatch.Latitude, plantMatch.Longitude, effLat, effLon);

                    if (dist <= thresholdM)
                    {
                        usedPlantIds.Add(plantMatch.Id);
                        candidate.ApplyReview(
                            decision: MappingCandidateReviewDecision.MatchExisting,
                            correctedPosition: null,
                            correctedRowIndex: plantMatch.RowIndex,
                            correctedColumnIndex: plantMatch.ColumnIndex,
                            correctedMatchedPlantId: plantMatch.Id,
                            reviewerId: actorId,
                            reason: $"Tự động ghép theo hàng {row.Value} cột {col.Value} ({dist:F2}m)",
                            reviewedAt: now);

                        matchedItems.Add(new AutoMatchedItemDto(
                            CandidateId: candidate.CandidateId,
                            TreeId: candidate.TreeId,
                            MatchedPlantId: plantMatch.Id,
                            MatchedPlantCode: plantMatch.PlantCode,
                            RowIndex: plantMatch.RowIndex,
                            ColumnIndex: plantMatch.ColumnIndex,
                            DistanceM: Math.Round(dist, 2)));
                    }
                }
            }
        }

        // Bước 3: Ghép theo khoảng cách Geodesic gần nhất nếu duy nhất trong ngưỡng
        foreach (var candidate in candidatesToMatch)
        {
            if (candidate.ReviewDecision == MappingCandidateReviewDecision.MatchExisting && candidate.CorrectedMatchedPlantId.HasValue)
            {
                continue;
            }

            var effLat = candidate.CorrectedPosition?.Y ?? candidate.OriginalPosition.Y;
            var effLon = candidate.CorrectedPosition?.X ?? candidate.OriginalPosition.X;

            ExistingPlantRow? nearestPlant = null;
            var minDistance = double.MaxValue;

            foreach (var plant in existingPlants)
            {
                if (usedPlantIds.Contains(plant.Id)) continue;

                var dist = GeodesicSpatialCalculator.CalculateDistanceMeters(
                    plant.Latitude, plant.Longitude, effLat, effLon);

                if (dist < minDistance)
                {
                    minDistance = dist;
                    nearestPlant = plant;
                }
            }

            if (nearestPlant is not null && minDistance <= thresholdM)
            {
                usedPlantIds.Add(nearestPlant.Id);
                candidate.ApplyReview(
                    decision: MappingCandidateReviewDecision.MatchExisting,
                    correctedPosition: null,
                    correctedRowIndex: nearestPlant.RowIndex,
                    correctedColumnIndex: nearestPlant.ColumnIndex,
                    correctedMatchedPlantId: nearestPlant.Id,
                    reviewerId: actorId,
                    reason: $"Tự động ghép theo khoảng cách gần nhất ({minDistance:F2}m)",
                    reviewedAt: now);

                matchedItems.Add(new AutoMatchedItemDto(
                    CandidateId: candidate.CandidateId,
                    TreeId: candidate.TreeId,
                    MatchedPlantId: nearestPlant.Id,
                    MatchedPlantCode: nearestPlant.PlantCode,
                    RowIndex: nearestPlant.RowIndex,
                    ColumnIndex: nearestPlant.ColumnIndex,
                    DistanceM: Math.Round(minDistance, 2)));
            }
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
