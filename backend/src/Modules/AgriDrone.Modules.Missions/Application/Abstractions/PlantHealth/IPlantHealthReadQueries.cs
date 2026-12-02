namespace AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;

internal interface IPlantHealthReadQueries
{
    Task<bool> IsLatestPublishedResultWithdrawnAsync(Guid farmId, CancellationToken cancellationToken);

    Task<bool> HasPendingResultPaymentAsync(Guid farmId, CancellationToken cancellationToken);

    Task<PlantHealthMapVersion?> FindPublishedLegacyMapAsync(Guid farmId, CancellationToken cancellationToken);

    Task<bool> HasNonCancelledV3OrderAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<PlantHealthMapPlant>> ListLegacyMapPlantsAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<PlantHealthMapObservation>> ListLegacyMapObservationsAsync(Guid farmId, CancellationToken cancellationToken);

    Task<string?> FindApprovedBoundaryGeoJsonAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<PlantHealthMapZone>> ListVisibleZonesAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<PlantHealthMapZoneMember>> ListCurrentZoneMembersAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<FlaggedObservationData>> ListFlaggedObservationsAsync(
        Guid farmId, Guid tenantId, Guid managerProfileId, CancellationToken cancellationToken);
}

internal sealed record PlantHealthMapVersion(
    Guid Id,
    Guid TenantId,
    Guid SourceMissionId,
    string Status,
    double? GridBearingDeg,
    double? PlantSpacingM,
    double? RowSpacingM);

internal sealed record PlantHealthMapPlant(
    Guid Id,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude,
    string? LifecycleStatus);

internal sealed record PlantHealthMapObservation(
    Guid Id,
    Guid MissionId,
    Guid? SuggestedPlantId,
    decimal? DetectionConfidence,
    decimal? GpsDistanceM,
    string? MatchingParametersJson);

internal sealed record PlantHealthMapZone(
    Guid Id,
    Guid ZoneKey,
    string Status,
    string? GeometryGeoJson,
    string? ProposalEvidenceJson,
    string? RecommendationsJson,
    string? ConditionCode,
    string? ConditionName);

internal sealed record PlantHealthMapZoneMember(
    Guid ZoneId,
    Guid PlantId,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude);

internal sealed record FlaggedObservationData(
    Guid ObservationId,
    Guid MissionId,
    double? DetectedLat,
    double? DetectedLon,
    double? GpsDistanceMeters,
    double? DetectionConfidence,
    string? MatchingParametersJson,
    Guid? SuggestedPlantId);
