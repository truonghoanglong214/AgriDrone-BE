namespace AgriDrone.Modules.Surveys.Application.Features.Reports;

public sealed record FinancialReportPeriod(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string PeriodType = FinancialReportPeriod.TypeMonth,
    int Year = 2000,
    int? Month = null,
    int? Quarter = null,
    int MonthCount = 1)
{
    public const string TypeMonth = "MONTH";
    public const string TypeQuarter = "QUARTER";
    public const string TypeYear = "YEAR";

    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static FinancialReportPeriod Create(int year, int month)
    {
        ValidateYear(year);
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        var start = new DateTimeOffset(year, month, 1, 0, 0, 0, VietnamOffset);
        return new(
            start.ToUniversalTime(),
            start.AddMonths(1).ToUniversalTime(),
            TypeMonth,
            year,
            Month: month,
            Quarter: null,
            MonthCount: 1);
    }

    public static FinancialReportPeriod CreateQuarter(int year, int quarter)
    {
        ValidateYear(year);
        ArgumentOutOfRangeException.ThrowIfLessThan(quarter, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quarter, 4);
        var startMonth = ((quarter - 1) * 3) + 1;
        var start = new DateTimeOffset(year, startMonth, 1, 0, 0, 0, VietnamOffset);
        return new(
            start.ToUniversalTime(),
            start.AddMonths(3).ToUniversalTime(),
            TypeQuarter,
            year,
            Month: null,
            Quarter: quarter,
            MonthCount: 3);
    }

    public static FinancialReportPeriod CreateYear(int year)
    {
        ValidateYear(year);
        var start = new DateTimeOffset(year, 1, 1, 0, 0, 0, VietnamOffset);
        return new(
            start.ToUniversalTime(),
            start.AddYears(1).ToUniversalTime(),
            TypeYear,
            year,
            Month: null,
            Quarter: null,
            MonthCount: 12);
    }

    public static bool TryResolve(
        int year,
        int? month,
        int? quarter,
        string? periodType,
        out FinancialReportPeriod? period)
    {
        period = null;
        if (year is < 2000 or > 9998)
            return false;

        var normalizedType = string.IsNullOrWhiteSpace(periodType)
            ? null
            : periodType.Trim().ToUpperInvariant();

        if (normalizedType is not (null or TypeMonth or TypeQuarter or TypeYear))
            return false;

        if (month.HasValue && quarter.HasValue)
            return false;

        var effectiveType = normalizedType ?? (month.HasValue
            ? TypeMonth
            : quarter.HasValue
                ? TypeQuarter
                : TypeYear);

        switch (effectiveType)
        {
            case TypeMonth:
                if (month is not (>= 1 and <= 12) || quarter.HasValue)
                    return false;
                period = Create(year, month.Value);
                return true;

            case TypeQuarter:
                if (quarter is not (>= 1 and <= 4) || month.HasValue)
                    return false;
                period = CreateQuarter(year, quarter.Value);
                return true;

            case TypeYear:
                if (month.HasValue || quarter.HasValue)
                    return false;
                period = CreateYear(year);
                return true;

            default:
                return false;
        }
    }

    public IReadOnlyList<FinancialReportPeriod> GetMonthSubPeriods()
    {
        var startMonth = PeriodType switch
        {
            TypeMonth => Month ?? 1,
            TypeQuarter => (((Quarter ?? 1) - 1) * 3) + 1,
            _ => 1
        };

        var result = new FinancialReportPeriod[Math.Max(1, MonthCount)];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = Create(Year, startMonth + i);
        }

        return result;
    }

    public bool Contains(DateTimeOffset? timestamp) => timestamp >= StartUtc && timestamp < EndUtc;

    private static void ValidateYear(int year)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9998);
    }
}
