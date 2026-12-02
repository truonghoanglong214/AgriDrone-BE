using AgriDrone.Modules.Farms.Domain.Maps.Staging;

namespace AgriDrone.Modules.Farms.Infrastructure.Queries;

internal static class MappingCandidateReadFilters
{
    public static IQueryable<MappingCandidate> WithAcceptedReviewDecision(
        this IQueryable<MappingCandidate> candidates) =>
        candidates.Where(candidate =>
            candidate.ReviewDecision == MappingCandidateReviewDecision.CreateNew ||
            candidate.ReviewDecision == MappingCandidateReviewDecision.MatchExisting ||
            candidate.ReviewDecision == MappingCandidateReviewDecision.Relocate ||
            candidate.ReviewDecision == MappingCandidateReviewDecision.Replace);
}
