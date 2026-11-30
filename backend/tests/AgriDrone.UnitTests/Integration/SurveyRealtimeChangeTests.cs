using System.Text.Json;
using AgriDrone.IntegrationContracts.Surveys;
using Xunit;

namespace AgriDrone.UnitTests.Integration;

public sealed class SurveyRealtimeChangeTests
{
    [Fact]
    public void RequestFrameIncludesOnlyTypeAndRequestId()
    {
        var requestId = Guid.NewGuid();
        var change = new SurveyRealtimeChange(SurveyRealtimeChange.Request, RequestId: requestId);
        using var json = JsonSerializer.SerializeToDocument(change, JsonSerializerOptions.Web);
        var payload = json.RootElement;

        Assert.Equal("SURVEY_REQUEST", payload.GetProperty("type").GetString());
        Assert.Equal(requestId, payload.GetProperty("requestId").GetGuid());
        Assert.Equal(2, payload.EnumerateObject().Count());
    }

    [Theory]
    [InlineData(SurveyRealtimeChange.Order, "SURVEY_ORDER")]
    [InlineData(SurveyRealtimeChange.Payment, "SURVEY_PAYMENT")]
    [InlineData(SurveyRealtimeChange.Result, "SURVEY_RESULT")]
    [InlineData(SurveyRealtimeChange.QualityRefund, "QUALITY_REFUND")]
    public void OrderFrameIncludesOnlyTypeOrderIdAndFarmId(string type, string expectedType)
    {
        var orderId = Guid.NewGuid();
        var farmId = Guid.NewGuid();
        var change = new SurveyRealtimeChange(type, OrderId: orderId, FarmId: farmId);
        using var json = JsonSerializer.SerializeToDocument(change, JsonSerializerOptions.Web);
        var payload = json.RootElement;

        Assert.Equal(expectedType, payload.GetProperty("type").GetString());
        Assert.Equal(orderId, payload.GetProperty("orderId").GetGuid());
        Assert.Equal(farmId, payload.GetProperty("farmId").GetGuid());
        Assert.Equal(3, payload.EnumerateObject().Count());
    }
}
