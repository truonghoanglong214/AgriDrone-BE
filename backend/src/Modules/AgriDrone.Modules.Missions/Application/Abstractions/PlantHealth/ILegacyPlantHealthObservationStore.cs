using AgriDrone.Modules.Missions.Domain.Observations;

namespace AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;

internal interface ILegacyPlantHealthObservationStore
{
    Task<LegacyObservationForReview?> FindForReviewAsync(
        Guid observationId, Guid farmId, CancellationToken cancellationToken);

    Task<LegacyFlaggedObservation?> FindFlaggedAsync(
        Guid observationId, Guid farmId, CancellationToken cancellationToken);

    Task<string?> GetRequiredOrderReviewAsync(Guid observationId, Guid farmId, CancellationToken cancellationToken);

    Task SetStatusAsync(
        Guid observationId, ObservationReviewStatus status, DateTimeOffset reviewedAt, CancellationToken cancellationToken);

    Task SetResolvedPlantAsync(Guid observationId, Guid plantId, ObservationReviewStatus status,
        DateTimeOffset reviewedAt, CancellationToken cancellationToken);

    Task<bool> HasOtherActiveDiseaseAsync(
        Guid farmId, Guid plantId, Guid observationId, CancellationToken cancellationToken);
}

internal sealed record LegacyObservationForReview(
    Guid MissionId,
    Guid? SuggestedPlantId,
    Guid? ResolvedPlantId,
    ObservationReviewStatus ReviewStatus,
    string? MatchingParametersJson);

internal sealed record LegacyFlaggedObservation(
    Guid MissionId,
    ObservationReviewStatus ReviewStatus,
    string ReviewStatusCode,
    double? DetectedLat,
    double? DetectedLon);
