namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IFarmBaseMapDetailQueries
{
    Task<string?> FindBoundaryGeoJsonAsync(Guid boundaryId, CancellationToken cancellationToken);

    Task<string?> FindApprovedBoundaryGeoJsonAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<SnapshotPlantQueryRow>> GetSnapshotPlantsAsync(Guid farmId, Guid versionId, Guid surveyOrderId, CancellationToken cancellationToken);

    Task<List<PlantQueryRow>> GetVersionPlantsAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken);

    Task<List<VersionCandidateLinkRow>> GetCandidateLinksAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken);

    Task<List<CandidateQueryRow>> GetHistoricalCandidatesAsync(Guid versionId, CancellationToken cancellationToken);

    Task<List<CandidateQueryRow>> GetDraftCandidatesAsync(Guid versionId, CancellationToken cancellationToken);

    Task<List<ManualChangeEventRow>> GetManualChangesAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken);
}

internal sealed record PlantQueryRow(
    Guid Id,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude,
    string LifecycleStatus,
    Guid? PlantProfileId);

internal sealed record SnapshotPlantQueryRow(
    Guid Id,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude,
    string LifecycleStatus,
    Guid? PlantProfileId,
    Guid? MappingCandidateId);

internal sealed record VersionCandidateLinkRow(
    Guid SourceCandidateId,
    Guid? PlantProfileId,
    Guid? TargetPlantId);

internal sealed record CandidateQueryRow(
    Guid CandidateId,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude);

internal sealed record ManualChangeEventRow(
    Guid Id,
    Guid? PlantId,
    string ChangeType,
    string Source,
    int? OldRow,
    int? NewRow,
    int? OldCol,
    int? NewCol,
    double? OldLat,
    double? OldLon,
    double? NewLat,
    double? NewLon,
    string? OldLifecycleStatus,
    string? NewLifecycleStatus,
    string? Notes,
    DateTimeOffset CreatedAt);
