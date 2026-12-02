using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.SharedKernel.Domain.Spatial;
using NetTopologySuite.Geometries;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.ExistingPlantMatching;

internal enum PlantMatchMethod
{
    Reviewed,
    Nearest,
    Reference,
    Unavailable
}

internal sealed record PlantMatch(ExistingPlantRow Plant, double DistanceM, PlantMatchMethod Method);

/// <summary>
/// Dùng chung cho gợi ý ghép cây (GET draft) và tự động ghép (auto-match) để hai nơi luôn cho cùng kết quả,
/// và khớp điều kiện của bước duyệt nội bộ (FarmBaseMapInternalApprovalOrchestrator).
/// </summary>
internal static class ExistingPlantMatcher
{
    /// <summary>Điểm đã được người duyệt (hoặc lần auto-match trước) gắn với một cây cũ.</summary>
    public static bool HoldsExistingPlant(MappingCandidate candidate) =>
        (candidate.ReviewDecision is MappingCandidateReviewDecision.MatchExisting
            or MappingCandidateReviewDecision.Relocate
            or MappingCandidateReviewDecision.Replace) &&
        candidate.CorrectedMatchedPlantId.HasValue;

    public static double DistanceM(MappingCandidate candidate, ExistingPlantRow plant) =>
        DistanceM(candidate.CorrectedPosition ?? candidate.OriginalPosition, plant);

    public static double DistanceM(Point position, ExistingPlantRow plant) =>
        GeodesicSpatialCalculator.CalculateDistanceMeters(plant.Latitude, plant.Longitude, position.Y, position.X);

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
    /// A candidate can be recommended or auto-matched to its nearest active plant within the threshold.
    /// When candidates compete for the same plant, only the closest one can claim it.
    /// Draft suggestions also show blocked neighbors and code/grid references for manual review.
    /// </summary>
    public static Dictionary<Guid, PlantMatch> Assign(
        IEnumerable<MappingCandidate> candidates,
        IReadOnlyList<ExistingPlantRow> plants,
        IReadOnlySet<Guid> reservedPlantIds,
        double maxDistanceM,
        bool includeReviewReferences)
    {
        var matches = new Dictionary<Guid, PlantMatch>();
        var used = new HashSet<Guid>(reservedPlantIds);
        var targets = candidates.ToList();
        var nearestMatches = targets
            .Select(candidate => (candidate.CandidateId, Match: plants
                .Select(plant => new PlantMatch(plant, DistanceM(candidate, plant), PlantMatchMethod.Nearest))
                .Where(match => match.DistanceM <= maxDistanceM)
                .OrderBy(match => match.DistanceM)
                .ThenBy(match => match.Plant.Id)
                .FirstOrDefault()))
            .Where(candidate => candidate.Match is not null)
            .OrderBy(candidate => candidate.Match!.DistanceM)
            .ThenBy(candidate => candidate.CandidateId);

        foreach (var candidate in nearestMatches)
        {
            var match = candidate.Match!;
            if (used.Add(match.Plant.Id))
            {
                matches.Add(candidate.CandidateId, match);
            }
            else if (includeReviewReferences)
            {
                matches.Add(candidate.CandidateId, match with { Method = PlantMatchMethod.Unavailable });
            }
        }

        if (includeReviewReferences)
        {
            var plantsById = plants.ToDictionary(plant => plant.Id);
            foreach (var candidate in targets.Where(candidate => !matches.ContainsKey(candidate.CandidateId)))
            {
                var row = candidate.CorrectedRowIndex ?? candidate.ProposedRowIndex;
                var column = candidate.CorrectedColumnIndex ?? candidate.ProposedColumnIndex;
                var reference = plantsById.GetValueOrDefault(candidate.ProposedMatchedPlantId ?? Guid.Empty)
                    ?? plants.FirstOrDefault(plant => string.Equals(plant.PlantCode, candidate.TreeId?.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? (row.HasValue && column.HasValue
                        ? plants.FirstOrDefault(plant => plant.RowIndex == row && plant.ColumnIndex == column)
                        : null);
                if (reference is not null)
                {
                    matches.Add(candidate.CandidateId, new PlantMatch(
                        reference, DistanceM(candidate, reference), PlantMatchMethod.Reference));
                }
            }
        }

        return matches;
    }
}
