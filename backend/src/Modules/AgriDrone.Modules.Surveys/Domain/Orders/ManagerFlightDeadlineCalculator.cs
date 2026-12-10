using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Domain;

public sealed record ManagerFlightDeadlineResult(
    DateOnly DeadlineLocalDate,
    DateTimeOffset DeadlineAtUtc,
    string TimeZoneId);

public static class ManagerFlightDeadlineCalculator
{
    public const string DefaultTimeZoneId = "Asia/Ho_Chi_Minh";

    // PostgreSQL timestamptz stores microsecond precision (10 ticks per microsecond).
    private static readonly TimeOnly EndOfDayMicrosecond =
        new TimeOnly(23, 59, 59, 999).Add(TimeSpan.FromTicks(9990));

    public static ManagerFlightDeadlineResult Calculate(
        DateTimeOffset assignedAtUtc,
        int deadlineDays,
        string timeZoneId = DefaultTimeZoneId)
    {
        DomainGuard.Utc(assignedAtUtc, nameof(assignedAtUtc));
        if (deadlineDays < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(deadlineDays),
                deadlineDays,
                "Deadline days must be at least 1.");
        }

        var normalizedTzId = string.IsNullOrWhiteSpace(timeZoneId)
            ? DefaultTimeZoneId
            : timeZoneId.Trim();
        var tz = TimeZoneInfo.FindSystemTimeZoneById(normalizedTzId);
        var localAssigned = TimeZoneInfo.ConvertTime(assignedAtUtc, tz);
        var targetLocalDate = DateOnly.FromDateTime(localAssigned.DateTime).AddDays(deadlineDays);

        return CreateResultForLocalDate(targetLocalDate, tz, normalizedTzId);
    }

    public static ManagerFlightDeadlineResult Extend(
        DateTimeOffset currentDeadlineAtUtc,
        DateTimeOffset nowUtc,
        int addedDays,
        string timeZoneId = DefaultTimeZoneId)
    {
        DomainGuard.Utc(currentDeadlineAtUtc, nameof(currentDeadlineAtUtc));
        DomainGuard.Utc(nowUtc, nameof(nowUtc));
        if (addedDays < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(addedDays),
                addedDays,
                "Added extension days must be at least 1.");
        }

        var anchor = currentDeadlineAtUtc > nowUtc ? currentDeadlineAtUtc : nowUtc;
        return Calculate(anchor, addedDays, timeZoneId);
    }

    private static ManagerFlightDeadlineResult CreateResultForLocalDate(
        DateOnly targetLocalDate,
        TimeZoneInfo tz,
        string timeZoneId)
    {
        var endOfLocalDay = targetLocalDate.ToDateTime(EndOfDayMicrosecond, DateTimeKind.Unspecified);
        var offset = tz.GetUtcOffset(endOfLocalDay);
        var utc = new DateTimeOffset(endOfLocalDay, offset).ToUniversalTime();

        return new ManagerFlightDeadlineResult(targetLocalDate, utc, timeZoneId);
    }
}
