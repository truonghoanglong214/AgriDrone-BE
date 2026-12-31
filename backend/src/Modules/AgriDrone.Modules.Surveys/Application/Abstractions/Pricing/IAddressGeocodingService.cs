namespace AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;

public sealed record GeocodeSuggestion(
    string DisplayName,
    string? AddressLine1,
    string? AddressLine2,
    double Latitude,
    double Longitude,
    string? City,
    string? State,
    string? Country,
    string? ResultType);

public interface IAddressGeocodingService
{
    Task<IReadOnlyList<GeocodeSuggestion>> SearchVietnamAsync(
        string query,
        int limit = 5,
        CancellationToken cancellationToken = default);
}

