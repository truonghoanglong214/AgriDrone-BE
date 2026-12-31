using System.Net;
using System.Text;
using AgriDrone.Modules.Surveys.Infrastructure.Pricing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AgriDrone.UnitTests.Surveys.Pricing;

public sealed class GeoapifyAddressGeocodingServiceTests
{
    [Fact]
    public async Task SearchVietnamAsyncParsesGeoapifyAutocompleteResults()
    {
        const string json = """
            {
              "results": [
                {
                  "formatted": "Hàm Thuận Nam, Bình Thuận, Việt Nam",
                  "address_line1": "Hàm Thuận Nam",
                  "address_line2": "Bình Thuận, Việt Nam",
                  "lat": 10.9036,
                  "lon": 107.9814,
                  "county": "Huyện Hàm Thuận Nam",
                  "state": "Tỉnh Bình Thuận",
                  "country": "Việt Nam",
                  "result_type": "county"
                }
              ]
            }
            """;

        Uri? capturedUri = null;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedUri = req.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key-456" });
        var sut = new GeoapifyAddressGeocodingService(client, opts, NullLogger<GeoapifyAddressGeocodingService>.Instance);

        var results = await sut.SearchVietnamAsync("Ham Thuan Nam", limit: 5);

        var item = Assert.Single(results);
        Assert.Equal("Hàm Thuận Nam, Bình Thuận, Việt Nam", item.DisplayName);
        Assert.Equal("Hàm Thuận Nam", item.AddressLine1);
        Assert.Equal("Bình Thuận, Việt Nam", item.AddressLine2);
        Assert.Equal(10.9036, item.Latitude);
        Assert.Equal(107.9814, item.Longitude);
        Assert.Equal("Huyện Hàm Thuận Nam", item.City);
        Assert.Equal("Tỉnh Bình Thuận", item.State);
        Assert.Equal("Việt Nam", item.Country);
        Assert.Equal("county", item.ResultType);

        Assert.NotNull(capturedUri);
        var pathAndQuery = capturedUri!.PathAndQuery;
        Assert.Contains("/v1/geocode/autocomplete?", pathAndQuery, StringComparison.Ordinal);
        Assert.Contains("filter=countrycode:vn", pathAndQuery, StringComparison.Ordinal);
        Assert.Contains("lang=vi", pathAndQuery, StringComparison.Ordinal);
        Assert.Contains("format=json", pathAndQuery, StringComparison.Ordinal);
        Assert.Contains("limit=5", pathAndQuery, StringComparison.Ordinal);
        Assert.Contains("apiKey=test-key-456", pathAndQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchVietnamAsyncSkipsExternalCallWhenQueryTooShortOrKeyMissing()
    {
        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };

        var withKey = new GeoapifyAddressGeocodingService(
            client,
            Options.Create(new GeoapifyOptions { ApiKey = "test-key" }),
            NullLogger<GeoapifyAddressGeocodingService>.Instance);
        Assert.Empty(await withKey.SearchVietnamAsync("a"));

        var withoutKey = new GeoapifyAddressGeocodingService(
            client,
            Options.Create(new GeoapifyOptions { ApiKey = "" }),
            NullLogger<GeoapifyAddressGeocodingService>.Instance);
        Assert.Empty(await withoutKey.SearchVietnamAsync("Củ Chi"));

        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task SearchVietnamAsyncCachesResultsByNormalizedLowercaseQuery()
    {
        var callCount = 0;
        const string json = """
            {
              "results": [
                {
                  "formatted": "Củ Chi, Thành phố Hồ Chí Minh, Việt Nam",
                  "lat": 11.0067,
                  "lon": 106.5133
                }
              ]
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key", CacheTtlHours = 6 });
        var sut = new GeoapifyAddressGeocodingService(client, opts, NullLogger<GeoapifyAddressGeocodingService>.Instance, cache);

        var first = await sut.SearchVietnamAsync("  Củ Chi ");
        var second = await sut.SearchVietnamAsync("củ chi");

        Assert.Equal(1, callCount);
        Assert.Single(first);
        Assert.Equal(first[0].DisplayName, second[0].DisplayName);
    }

    [Fact]
    public async Task SearchVietnamAsyncReturnsEmptyAndDoesNotCacheOnError()
    {
        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key", CacheTtlHours = 6 });
        var sut = new GeoapifyAddressGeocodingService(client, opts, NullLogger<GeoapifyAddressGeocodingService>.Instance, cache);

        Assert.Empty(await sut.SearchVietnamAsync("Long An"));
        Assert.Empty(await sut.SearchVietnamAsync("Long An"));
        Assert.Equal(2, callCount);
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}

