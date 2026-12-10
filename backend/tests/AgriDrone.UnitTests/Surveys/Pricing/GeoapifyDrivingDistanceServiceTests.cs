using System.Net;
using System.Text;
using AgriDrone.Modules.Surveys.Infrastructure.Pricing;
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

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}

