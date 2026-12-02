using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.SharedInfrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class LegacyPlantHealthObservationStore(MissionsDbContext dbContext) : ILegacyPlantHealthObservationStore
{
    public async Task<LegacyObservationForReview?> FindForReviewAsync(
        Guid observationId, Guid farmId, CancellationToken cancellationToken)
    {
        var observation = await FindObservations(observationId, farmId)
            .Select(item => new
            {
                item.MissionId,
                item.SuggestedPlantId,
                item.ResolvedPlantId,
                item.ReviewStatus,
                item.MatchingParameters
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (observation is null)
            return null;

        using var parameters = observation.MatchingParameters;
        return new LegacyObservationForReview(
            observation.MissionId, observation.SuggestedPlantId, observation.ResolvedPlantId,
            observation.ReviewStatus, parameters?.RootElement.GetRawText());
    }

    public async Task<LegacyFlaggedObservation?> FindFlaggedAsync(
        Guid observationId, Guid farmId, CancellationToken cancellationToken)
    {
        var observation = await FindObservations(observationId, farmId)
            .Select(item => new
            {
                item.MissionId,
                item.ReviewStatus,
                Latitude = item.DetectedLocation == null ? (double?)null : item.DetectedLocation.Y,
                Longitude = item.DetectedLocation == null ? (double?)null : item.DetectedLocation.X
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (observation is null)
            return null;

        return new LegacyFlaggedObservation(
            observation.MissionId, observation.ReviewStatus,
            UpperSnakeCaseNameTranslator.Instance.TranslateMemberName(observation.ReviewStatus.ToString()),
            observation.Latitude, observation.Longitude);
    }

    public Task<string?> GetRequiredOrderReviewAsync(Guid observationId, Guid farmId, CancellationToken cancellationToken) =>
        PlantHealthLegacyWriteGuard.GetRequiredOrderReviewAsync(dbContext, observationId, farmId, cancellationToken);

    public Task SetStatusAsync(
        Guid observationId, ObservationReviewStatus status, DateTimeOffset reviewedAt, CancellationToken cancellationToken) =>
        dbContext.MissionPlantObservations.Where(item => item.Id == observationId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.ReviewStatus, status)
                .SetProperty(item => item.ReviewedAt, reviewedAt),
                cancellationToken);

    public Task SetResolvedPlantAsync(Guid observationId, Guid plantId, ObservationReviewStatus status,
        DateTimeOffset reviewedAt, CancellationToken cancellationToken) =>
        dbContext.MissionPlantObservations.Where(item => item.Id == observationId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.ResolvedPlantId, plantId)
                .SetProperty(item => item.SuggestedPlantId, plantId)
                .SetProperty(item => item.ReviewStatus, status)
                .SetProperty(item => item.ReviewedAt, reviewedAt),
                cancellationToken);

    public Task<bool> HasOtherActiveDiseaseAsync(
        Guid farmId, Guid plantId, Guid observationId, CancellationToken cancellationToken) =>
        dbContext.MissionPlantObservations
            .Where(item => item.FarmId == farmId && item.Id != observationId &&
                (item.SuggestedPlantId == plantId || item.ResolvedPlantId == plantId) &&
                item.ReviewStatus != ObservationReviewStatus.Rejected)
            .Select(item => item.MatchingParameters.RootElement.GetProperty("class_name").GetString())
            .AnyAsync(className => className != null && !EF.Functions.ILike(className, "Healthy%"), cancellationToken);

    private IQueryable<MissionPlantObservation> FindObservations(Guid observationId, Guid farmId) =>
        dbContext.MissionPlantObservations.AsNoTracking()
            .Where(item => item.Id == observationId && item.FarmId == farmId);
}
