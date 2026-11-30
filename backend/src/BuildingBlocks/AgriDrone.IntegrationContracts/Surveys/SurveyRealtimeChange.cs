using System.Text.Json.Serialization;

namespace AgriDrone.IntegrationContracts.Surveys;

public sealed record SurveyRealtimeChange(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RequestId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? OrderId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? FarmId = null)
{
    public const string Request = "SURVEY_REQUEST";
    public const string Order = "SURVEY_ORDER";
    public const string Payment = "SURVEY_PAYMENT";
    public const string Result = "SURVEY_RESULT";
    public const string QualityRefund = "QUALITY_REFUND";
}
