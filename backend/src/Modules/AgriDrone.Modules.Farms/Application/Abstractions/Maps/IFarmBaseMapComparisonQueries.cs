using AgriDrone.Modules.Farms.Domain.Maps;

namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IFarmBaseMapComparisonQueries
{
    Task<List<ChangeEventRow>> GetChangeEventsAsync(Guid farmId, Guid[] versionIds, DateTimeOffset fromDate, DateTimeOffset toDate, bool manualOnly, CancellationToken cancellationToken);

    Task<List<ReplaceLinkRow>> GetReplaceLinksAsync(Guid farmId, int fromVersionNumber, int toVersionNumber, CancellationToken cancellationToken);

    Task<(bool IsV3Snapshot, List<PoleRow> Poles)> LoadVersionPolesAsync(
        Guid farmId,
        FarmBaseMapVersion version,
        CancellationToken cancellationToken);
}

internal sealed record PoleRow(
    Guid CandidateId,
    Guid? TargetPlantId,
    Guid? PlantProfileId,
    Guid? TargetPlantProfileId,
    string? PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Lat,
    double Lon,
    double? PrevLat,
    double? PrevLon,
    string ReviewDecision);

internal sealed record ReplaceLinkRow(
    Guid OldProfileId,
    Guid NewProfileId);

internal sealed record ChangeEventRow(
    Guid Id,
    Guid? PlantId,
    string ChangeType,
    double? OldLat,
    double? OldLon,
    double? NewLat,
    double? NewLon,
    int? OldRow,
    int? NewRow,
    int? OldCol,
    int? NewCol,
    string? Notes,
    DateTimeOffset CreatedAt);
