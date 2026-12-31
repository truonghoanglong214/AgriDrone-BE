using System.Net;
using System.Text;
using AgriDrone.Modules.Surveys.Infrastructure.Pricing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AgriDrone.UnitTests.Surveys.Pricing;

public sealed class GeoapifyDrivingDistanceServiceTests
{
    [Fact]
    public async Task CalculateCarDistanceKmAsyncReturnsGeoapifyDistanceAndDurationOnSuccess()
    {
        const string json = """
            {
              "sources_to_targets": [
                [
                  { "distance": 167681, "time": 5927.521, "source_index": 0, "target_index": 0 }
                ]
              ]
            }
            """;

        Uri? capturedUri = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedUri = req.RequestUri;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key-123" });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance);

        var result = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);

        Assert.Equal(GeoapifyDrivingDistanceService.GeoapifySource, result.Source);
        Assert.Equal(167.7m, result.DistanceKm);
        Assert.Equal(99, result.EstimatedDurationMinutes);
        Assert.NotNull(capturedUri);
        Assert.Contains("/v1/routematrix?apiKey=test-key-123", capturedUri!.PathAndQuery, StringComparison.Ordinal);
        Assert.NotNull(capturedBody);
        Assert.Contains("\"mode\":\"drive\"", capturedBody!, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"short\"", capturedBody!, StringComparison.Ordinal);
        Assert.Contains("106.7009,10.7769", capturedBody!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CalculateCarDistanceKmAsyncFallsBackToHaversineWhenApiKeyIsMissing()
    {
        var called = false;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            called = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "", FallbackRoadFactor = 1.3m });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance);

        var result = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);

        Assert.False(called);
        Assert.Equal(GeoapifyDrivingDistanceService.FallbackSource, result.Source);
        Assert.True(result.DistanceKm is > 180m and < 220m);
        Assert.Null(result.EstimatedDurationMinutes);
    }

    [Fact]
    public async Task CalculateCarDistanceKmAsyncFallsBackToHaversineWhenGeoapifyReturns500()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key" });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance);

        var result = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);

        Assert.Equal(GeoapifyDrivingDistanceService.FallbackSource, result.Source);
        Assert.True(result.DistanceKm > 0m);
    }

    [Fact]
    public async Task CalculateCarDistanceKmAsyncFallsBackToHaversineWhenNetworkThrows()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Simulated offline network"));

        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key" });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance);

        var result = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);

        Assert.Equal(GeoapifyDrivingDistanceService.FallbackSource, result.Source);
        Assert.True(result.DistanceKm > 0m);
    }

    [Fact]
    public async Task CalculateCarDistanceKmAsyncCachesGeoapifyResultByRoundedCoordinates()
    {
        var callCount = 0;
        const string json = """
            {
              "sources_to_targets": [
                [
                  { "distance": 60000, "time": 3600, "source_index": 0, "target_index": 0 }
                ]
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
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key", CacheTtlHours = 24 });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance, cache);

        var first = await sut.CalculateCarDistanceKmAsync(10.77691, 106.70091, 10.92891, 108.10211);
        var second = await sut.CalculateCarDistanceKmAsync(10.77694, 106.70094, 10.92894, 108.10214);

        Assert.Equal(1, callCount);
        Assert.Equal(60.0m, first.DistanceKm);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task CalculateCarDistanceKmAsyncDoesNotCacheFallbackResults()
    {
        var callCount = 0;
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.geoapify.com") };
        var opts = Options.Create(new GeoapifyOptions { ApiKey = "test-key", CacheTtlHours = 24 });
        var sut = new GeoapifyDrivingDistanceService(client, opts, NullLogger<GeoapifyDrivingDistanceService>.Instance, cache);

        var first = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);
        var second = await sut.CalculateCarDistanceKmAsync(10.7769, 106.7009, 10.9289, 108.1021);

        Assert.Equal(2, callCount);
        Assert.Equal(GeoapifyDrivingDistanceService.FallbackSource, first.Source);
        Assert.Equal(GeoapifyDrivingDistanceService.FallbackSource, second.Source);
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}

