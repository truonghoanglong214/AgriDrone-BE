using System.Globalization;
using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Infrastructure.Pricing;

public sealed class GeoapifyAddressGeocodingService(
    HttpClient httpClient,
    IOptions<GeoapifyOptions> options,
    ILogger<GeoapifyAddressGeocodingService> logger,
    IMemoryCache? memoryCache = null) : IAddressGeocodingService
{
    private const int MinQueryLength = 2;
    private const int MaxQueryLength = 200;
    private const int MinLimit = 1;
    private const int MaxLimit = 8;

    public async Task<IReadOnlyList<GeocodeSuggestion>> SearchVietnamAsync(
        string query,
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeQuery(query);
        if (normalized.Length < MinQueryLength)
        {
            return [];
        }

        var clampedLimit = Math.Clamp(limit, MinLimit, MaxLimit);
        var opt = options.Value;
        var apiKey = opt.ApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return [];
        }

        var cacheKey = BuildCacheKey(normalized, clampedLimit);
        if (memoryCache is not null &&
            memoryCache.TryGetValue(cacheKey, out IReadOnlyList<GeocodeSuggestion>? cached) &&
            cached is not null)
        {
            return cached;
        }

        try
        {
            var requestUri = string.Create(
                CultureInfo.InvariantCulture,
                $"/v1/geocode/autocomplete?text={Uri.EscapeDataString(normalized)}&filter=countrycode:vn&lang=vi&limit={clampedLimit}&format=json&apiKey={Uri.EscapeDataString(apiKey)}");

            using var response = await httpClient.GetAsync(requestUri, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Geoapify geocode autocomplete returned HTTP {StatusCode} for query length {Length}.",
                    (int)response.StatusCode,
                    normalized.Length);
                return [];
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            IReadOnlyList<GeocodeSuggestion> suggestions = ParseResults(doc.RootElement);

            if (memoryCache is not null && opt.CacheTtlHours > 0)
            {
                memoryCache.Set(
                    cacheKey,
                    suggestions,
                    TimeSpan.FromHours(Math.Clamp(opt.CacheTtlHours, 1, 24)));
            }

            return suggestions;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Geoapify geocode autocomplete request failed.");
            return [];
        }
    }

    internal static string BuildCacheKey(string normalizedQuery, int limit) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"geoapify:geocode:vn:{normalizedQuery.ToLowerInvariant()}:{limit}");

    private static string NormalizeQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return string.Empty;
        }

        var trimmed = query.Trim();
        return trimmed.Length > MaxQueryLength ? trimmed[..MaxQueryLength] : trimmed;
    }

    private static List<GeocodeSuggestion> ParseResults(JsonElement root)
    {
        if (!root.TryGetProperty("results", out var resultsElement) ||
            resultsElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<GeocodeSuggestion>();
        foreach (var entry in resultsElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("lat", out var latEl) || !latEl.TryGetDouble(out var lat) ||
                !entry.TryGetProperty("lon", out var lonEl) || !lonEl.TryGetDouble(out var lon))
            {
                continue;
            }

            if (lat is < -90 or > 90 || lon is < -180 or > 180)
            {
                continue;
            }

            var formatted = GetOptionalString(entry, "formatted");
            var line1 = GetOptionalString(entry, "address_line1");
            var line2 = GetOptionalString(entry, "address_line2");
            var city = GetOptionalString(entry, "city") ?? GetOptionalString(entry, "county");
            var state = GetOptionalString(entry, "state");
            var country = GetOptionalString(entry, "country");
            var resultType = GetOptionalString(entry, "result_type");

            var displayName = formatted
                ?? string.Join(", ", new[] { line1, line2 }.Where(s => !string.IsNullOrWhiteSpace(s)));

            if (string.IsNullOrWhiteSpace(displayName))
            {
                continue;
            }

            items.Add(new GeocodeSuggestion(
                DisplayName: displayName,
                AddressLine1: line1,
                AddressLine2: line2,
                Latitude: lat,
                Longitude: lon,
                City: city,
                State: state,
                Country: country,
                ResultType: resultType));
        }

        return items;
    }

    private static string? GetOptionalString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}

