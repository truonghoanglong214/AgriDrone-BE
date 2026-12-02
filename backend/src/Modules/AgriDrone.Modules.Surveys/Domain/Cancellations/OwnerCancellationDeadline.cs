namespace AgriDrone.Modules.Surveys.Domain;

public static class OwnerCancellationDeadline
{
    public static DateTimeOffset? Calculate(DateTimeOffset? captureStartAt, int hours) =>
        hours > 0 ? captureStartAt?.AddHours(-hours) : null;
}
