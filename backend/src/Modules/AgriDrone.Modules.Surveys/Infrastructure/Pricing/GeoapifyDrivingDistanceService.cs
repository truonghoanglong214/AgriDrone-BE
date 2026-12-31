using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Infrastructure.Pricing;

public sealed class GeoapifyOptions
{
    public const string SectionName = "Geoapify";

    public string BaseUrl { get; set; } = "https://api.geoapify.com";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 5;
    public decimal FallbackRoadFactor { get; set; } = 1.3m;
    public int CacheTtlHours { get; set; } = 24;
}

public sealed class GeoapifyDrivingDistanceService(
    HttpClient httpClient,
    IOptions<GeoapifyOptions> options,
    ILogger<GeoapifyDrivingDistanceService> logger,
    IMemoryCache? memoryCache = null) : IDrivingDistanceService
{
    public const string GeoapifySource = "GEOAPIFY";
    public const string FallbackSource = "FALLBACK_HAVERSINE";

    public async Task<DrivingDistanceResult> CalculateCarDistanceKmAsync(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng,
        CancellationToken cancellationToken = default)
    {
        var opt = options.Value;
        var apiKey = opt.ApiKey?.Trim();
        var cacheKey = BuildCoordinateCacheKey(originLat, originLng, destinationLat, destinationLng);

        if (memoryCache is not null &&
            memoryCache.TryGetValue(cacheKey, out DrivingDistanceResult? cached) &&
            cached is not null)
        {
            return cached;
        }

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            try
            {
                // Geoapify Route Matrix expects [longitude, latitude]; "short" prefers the shortest drivable car route
                var payload = new
                {
                    mode = "drive",
                    type = "short",
                    sources = new[] { new { location = new[] { originLng, originLat } } },
                    targets = new[] { new { location = new[] { destinationLng, destinationLat } } }
                };

                var requestUri = $"/v1/routematrix?apiKey={Uri.EscapeDataString(apiKey)}";
                using var response = await httpClient.PostAsJsonAsync(requestUri, payload, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

                    if (doc.RootElement.TryGetProperty("sources_to_targets", out var matrix) &&
                        matrix.ValueKind == JsonValueKind.Array &&
                        matrix.GetArrayLength() > 0 &&
                        matrix[0].ValueKind == JsonValueKind.Array &&
                        matrix[0].GetArrayLength() > 0 &&
                        matrix[0][0].TryGetProperty("distance", out var distanceElement) &&
                        distanceElement.TryGetDouble(out var meters) &&
                        meters >= 0)
                    {
                        int? durationMinutes = null;
                        if (matrix[0][0].TryGetProperty("time", out var timeElement) &&
                            timeElement.TryGetDouble(out var seconds) &&
                            seconds >= 0)
                        {
                            durationMinutes = (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
                        }

                        var km = Math.Round((decimal)(meters / 1000.0), 1, MidpointRounding.AwayFromZero);
                        var geoapifyResult = new DrivingDistanceResult(km, GeoapifySource, durationMinutes);

                        if (memoryCache is not null && opt.CacheTtlHours > 0)
                        {
                            memoryCache.Set(
                                cacheKey,
                                geoapifyResult,
                                TimeSpan.FromHours(Math.Clamp(opt.CacheTtlHours, 1, 168)));
                        }

                        return geoapifyResult;
                    }

                    logger.LogWarning("Geoapify routematrix response missing distance field; falling back to Haversine.");
                }
                else
                {
                    logger.LogWarning(
                        "Geoapify routematrix returned HTTP {StatusCode}; falling back to Haversine.",
                        (int)response.StatusCode);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Geoapify routematrix call failed; falling back to Haversine.");
            }
        }

        var roadFactor = opt.FallbackRoadFactor > 0m ? opt.FallbackRoadFactor : 1.3m;
        var haversineKm = CalculateHaversineKm(originLat, originLng, destinationLat, destinationLng) * roadFactor;
        var roundedFallbackKm = Math.Round(haversineKm, 1, MidpointRounding.AwayFromZero);

        return new DrivingDistanceResult(roundedFallbackKm, FallbackSource, null);
    }

    internal static string BuildCoordinateCacheKey(
        double originLat,
        double originLng,
        double destinationLat,
        double destinationLng) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"geoapify:drive:short:{Math.Round(originLat, 4):F4},{Math.Round(originLng, 4):F4}->{Math.Round(destinationLat, 4):F4},{Math.Round(destinationLng, 4):F4}");

    internal static decimal CalculateHaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var radLat1 = lat1 * Math.PI / 180.0;
        var radLat2 = lat2 * Math.PI / 180.0;

        var a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                Math.Cos(radLat1) * Math.Cos(radLat2) *
                Math.Sin(dLon / 2.0) * Math.Sin(dLon / 2.0);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        return (decimal)(EarthRadiusKm * c);
    }
}
