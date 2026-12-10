namespace AgriDrone.Modules.Surveys.Domain;

public enum ManagerDeadlineOverrunKind
{
    ExtensionRequest,
    OverrunExplanation
}

public enum ManagerDeadlineOverrunReviewStatus
{
    PendingAdminReview,
    Approved,
    Rejected
}

public static class ManagerDeadlineOverrunReasonCodes
{
    public const string WeatherAdverse = "WEATHER_ADVERSE";
    public const string CustomerReschedule = "CUSTOMER_RESCHEDULE";
    public const string EquipmentIncident = "EQUIPMENT_INCIDENT";
    public const string AirspaceRestriction = "AIRSPACE_RESTRICTION";
    public const string SiteAccessBlocked = "SITE_ACCESS_BLOCKED";
    public const string OtherVerified = "OTHER_VERIFIED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        WeatherAdverse,
        CustomerReschedule,
        EquipmentIncident,
        AirspaceRestriction,
        SiteAccessBlocked,
        OtherVerified
    };

    public static bool IsValid(string? code) =>
        !string.IsNullOrWhiteSpace(code) &&
        All.Contains(code.Trim().ToUpperInvariant());

    public static string Normalize(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidReasonCode",
                "Overrun reason code is required.");
        }

        var normalized = code.Trim().ToUpperInvariant();
        if (!All.Contains(normalized))
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidReasonCode",
                $"Unsupported overrun reason code '{code}'.");
        }

        return normalized;
    }
}
