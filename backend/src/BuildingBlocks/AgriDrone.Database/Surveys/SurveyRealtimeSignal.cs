using AgriDrone.IntegrationContracts.Surveys;

namespace AgriDrone.Database.Surveys;

internal readonly record struct SurveyRealtimeSignal(string Type, Guid ResourceId, Guid? PreviousManagerId = null)
{
    internal const string FarmAssignment = "FARM_ASSIGNMENT";
    internal const string ManagerRemoved = "MANAGER_REMOVED";

    public static bool TryParse(string payload, out SurveyRealtimeSignal signal)
    {
        signal = default;
        var parts = payload.Split(':');
        if (parts.Length < 2 || !Guid.TryParseExact(parts[1], "D", out var id) || id == Guid.Empty)
            return false;

        switch (parts[0])
        {
            case SurveyRealtimeChange.Request or SurveyRealtimeChange.Order or SurveyRealtimeChange.Payment or
                SurveyRealtimeChange.Result or SurveyRealtimeChange.QualityRefund or FarmAssignment when parts.Length == 2:
                signal = new SurveyRealtimeSignal(parts[0], id);
                return true;
            case ManagerRemoved when parts.Length == 3 &&
                Guid.TryParseExact(parts[2], "D", out var previousManagerId) && previousManagerId != Guid.Empty:
                signal = new SurveyRealtimeSignal(ManagerRemoved, id, previousManagerId);
                return true;
            default:
                return false;
        }
    }
}
