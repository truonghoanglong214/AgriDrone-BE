using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Domain.Spatial;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.ExistingPlantMatching;

internal sealed record ExistingPlantRow(
    Guid Id,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude);

internal enum PlantMatchMethod
{
    Reviewed,
    Proposed,
    PlantCode,
    Grid,
    Nearest
}

internal sealed record PlantMatch(ExistingPlantRow Plant, double DistanceM, PlantMatchMethod Method);

/// <summary>
/// Dùng chung cho gợi ý ghép cây (GET draft) và tự động ghép (auto-match) để hai nơi luôn cho cùng kết quả,
/// và khớp điều kiện của bước duyệt nội bộ (FarmBaseMapInternalApprovalOrchestrator).
/// </summary>
internal static class ExistingPlantMatcher
{
    /// <summary>
    /// Cây có thể ghép: plant ACTIVE của farm, có plant profile Active cùng tenant. Vị trí lấy theo
    /// plant_profiles.current_location, đúng vị trí bước duyệt nội bộ dùng để kiểm tra ngưỡng khoảng cách.
    /// </summary>
    public static Task<List<ExistingPlantRow>> LoadMatchablePlantsAsync(
        FarmsDbContext dbContext,
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<ExistingPlantRow>(
            @"SELECT p.id AS ""Id"",
                     p.plant_code AS ""PlantCode"",
                     p.row_index AS ""RowIndex"",
                     p.column_index AS ""ColumnIndex"",
                     ST_Y(pp.current_location::geometry) AS ""Latitude"",
                     ST_X(pp.current_location::geometry) AS ""Longitude""
              FROM plant.plants p
              JOIN plant.plant_profiles pp
                ON pp.id = p.plant_profile_id
               AND pp.farm_id = p.farm_id
               AND pp.tenant_id = {1}
               AND pp.status = 'Active'
              WHERE p.farm_id = {0} AND p.lifecycle_status::text = 'ACTIVE'",
            farmId,
            tenantId)
            .ToListAsync(cancellationToken);

    /// <summary>Điểm đã được người duyệt (hoặc lần auto-match trước) gắn với một cây cũ.</summary>
    public static bool HoldsExistingPlant(MappingCandidate candidate) =>
        (candidate.ReviewDecision is MappingCandidateReviewDecision.MatchExisting
            or MappingCandidateReviewDecision.Relocate
            or MappingCandidateReviewDecision.Replace) &&
        candidate.CorrectedMatchedPlantId.HasValue;

    public static double DistanceM(MappingCandidate candidate, ExistingPlantRow plant)
    {
        var position = candidate.CorrectedPosition ?? candidate.OriginalPosition;
        return GeodesicSpatialCalculator.CalculateDistanceMeters(plant.Latitude, plant.Longitude, position.Y, position.X);
    }

    /// <summary>
    /// Ngưỡng ghép hiệu lực: không vượt ngưỡng của lô vì bước duyệt nội bộ chặn mọi điểm lệch hơn ngưỡng lô.
    /// </summary>
    public static double EffectiveThresholdM(double batchThresholdM, double? requestedThresholdM)
    {
        var batchThreshold = double.IsFinite(batchThresholdM) && batchThresholdM > 0 ? batchThresholdM : 1.5;
        return requestedThresholdM is double requested && double.IsFinite(requested) && requested > 0
            ? Math.Min(requested, batchThreshold)
            : batchThreshold;
    }

    /// <summary>
    /// Gán mỗi cây cũ cho tối đa một điểm. Thứ tự ưu tiên: cây BE đã đề xuất sẵn, TreeId trùng mã cây, hàng/cột,
    /// rồi cặp (điểm, cây) gần nhất trên toàn lô. Bước gần nhất luôn giới hạn trong <paramref name="maxDistanceM"/>.
    /// <paramref name="strictDistance"/> = true (auto-match): mọi bước đều phải trong ngưỡng.
    /// false (gợi ý GET): bước đề xuất sẵn / mã / hàng-cột vẫn gợi ý dù lệch xa để FE đưa vào nhóm "Cần kiểm tra".
    /// </summary>
    public static Dictionary<Guid, PlantMatch> Assign(
        IEnumerable<MappingCandidate> candidates,
        IReadOnlyList<ExistingPlantRow> plants,
        IReadOnlySet<Guid> reservedPlantIds,
        double maxDistanceM,
        bool strictDistance)
    {
        var matches = new Dictionary<Guid, PlantMatch>();
        var used = new HashSet<Guid>(reservedPlantIds);
        var targets = candidates.ToList();
        var plantsById = plants.ToDictionary(p => p.Id);

        bool TryTake(MappingCandidate candidate, ExistingPlantRow? plant, PlantMatchMethod method)
        {
            if (plant is null || used.Contains(plant.Id))
            {
                return false;
            }

            var distance = DistanceM(candidate, plant);
            if (strictDistance && distance > maxDistanceM)
            {
                return false;
            }

            used.Add(plant.Id);
            matches[candidate.CandidateId] = new PlantMatch(plant, Math.Round(distance, 2), method);
            return true;
        }

        IEnumerable<MappingCandidate> Unmatched() => targets.Where(c => !matches.ContainsKey(c.CandidateId));

        foreach (var candidate in Unmatched().ToList())
        {
            if (candidate.ProposedMatchedPlantId is Guid proposedId)
            {
                TryTake(candidate, plantsById.GetValueOrDefault(proposedId), PlantMatchMethod.Proposed);
            }
        }

        foreach (var candidate in Unmatched().Where(c => !string.IsNullOrWhiteSpace(c.TreeId)).ToList())
        {
            var code = candidate.TreeId!.Trim();
            TryTake(candidate, plants.FirstOrDefault(p =>
                !used.Contains(p.Id) &&
                string.Equals(p.PlantCode, code, StringComparison.OrdinalIgnoreCase)), PlantMatchMethod.PlantCode);
        }

        foreach (var candidate in Unmatched().ToList())
        {
            var row = candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex;
            var column = candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex;
            if (row.HasValue && column.HasValue)
            {
                TryTake(candidate, plants.FirstOrDefault(p =>
                    !used.Contains(p.Id) && p.RowIndex == row && p.ColumnIndex == column), PlantMatchMethod.Grid);
            }
        }

        // Ghép gần nhất toàn cục: xét cặp gần nhất trước, kết quả không phụ thuộc thứ tự điểm trong lô.
        var pairs = Unmatched()
            .SelectMany(candidate => plants
                .Where(plant => !used.Contains(plant.Id))
                .Select(plant => (Candidate: candidate, Plant: plant, Distance: DistanceM(candidate, plant))))
            .Where(pair => pair.Distance <= maxDistanceM)
            .OrderBy(pair => pair.Distance)
            .ThenBy(pair => pair.Candidate.CandidateId)
            .ThenBy(pair => pair.Plant.Id);

        foreach (var pair in pairs)
        {
            if (!matches.ContainsKey(pair.Candidate.CandidateId) && !used.Contains(pair.Plant.Id))
            {
                used.Add(pair.Plant.Id);
                matches[pair.Candidate.CandidateId] = new PlantMatch(pair.Plant, Math.Round(pair.Distance, 2), PlantMatchMethod.Nearest);
            }
        }

        return matches;
    }
}
