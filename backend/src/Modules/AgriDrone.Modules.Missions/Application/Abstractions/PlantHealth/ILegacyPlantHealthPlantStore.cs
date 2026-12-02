namespace AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;

internal interface ILegacyPlantHealthPlantStore
{
    Task<List<Guid>> ListEnclosedPlantIdsAsync(Guid farmId, string geometryWkt, CancellationToken cancellationToken);

    Task UpdateConditionAsync(string conditionCode, Guid missionId, Guid? suggestedPlantId, CancellationToken cancellationToken);

    Task UpdatePlantHealthAsync(Guid plantId, Guid farmId, string healthCode, DateTimeOffset now, CancellationToken cancellationToken);

    Task<bool> HasActivePlantAsync(Guid plantId, Guid farmId, CancellationToken cancellationToken);

    Task UpdateScanHealthAsync(Guid missionId, Guid plantId, CancellationToken cancellationToken);

    Task<bool?> CheckLatestApprovedBoundaryAsync(double longitude, double latitude, Guid farmId, CancellationToken cancellationToken);

    Task<int> CountActivePlantCodeAsync(Guid farmId, string plantCode, CancellationToken cancellationToken);

    Task<Guid> FindModerateHealthLevelAsync(CancellationToken cancellationToken);

    Task AddDetectedPlantAsync(
        Guid plantId, Guid farmId, Guid? zoneId, string? plantCode, double longitude, double latitude,
        Guid healthLevelId, DateTimeOffset now, CancellationToken cancellationToken);

    Task AddRegistrationEventAsync(Guid farmId, Guid plantId, Guid observationId, string? reason, DateTimeOffset now, CancellationToken cancellationToken);

    Task AddDetectedPlantScanAsync(
        Guid scanId, Guid farmId, Guid plantId, Guid missionId, DateTimeOffset now, Guid healthLevelId, CancellationToken cancellationToken);
}
