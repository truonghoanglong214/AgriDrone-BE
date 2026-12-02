namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IFarmBaseMapPlantQueries
{
    Task<Dictionary<Guid, int>> GetActivePoleCountsByVersionAsync(Guid farmId, CancellationToken cancellationToken);

    Task<Dictionary<Guid, int>> GetManualChangeCountsByVersionAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<ExistingPlantRow>> LoadMatchablePlantsAsync(Guid tenantId, Guid farmId, CancellationToken cancellationToken);
}

internal sealed record ExistingPlantRow(
    Guid Id,
    string PlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double Latitude,
    double Longitude);
