namespace AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;

public sealed record DrivingDistanceResult(
    decimal DistanceKm,
    string Source,
    int? EstimatedDurationMinutes = null);

public interface IDrivingDistanceService
{
    Task<DrivingDistanceResult> CalculateCarDistanceKmAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        CancellationToken cancellationToken = default);
}

