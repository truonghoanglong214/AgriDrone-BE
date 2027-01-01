using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Domain.Surveys;

public sealed class ManagerFlightDeadlineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero); // 10:00:00 GMT+7

    [Fact]
    public void PolicyEnforcesDayBoundsAndOverrideFlag()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ManagerFlightDeadlinePolicy.Create(
                Guid.NewGuid(), 1, null, defaultDeadlineDays: 0, minAllowedDeadlineDays: 1,
                maxAllowedDeadlineDays: 30, allowPerOrderOverride: true, "Asia/Ho_Chi_Minh",
                T0, null, Guid.NewGuid(), T0, "INIT"));

        var lockedOverridePolicy = ManagerFlightDeadlinePolicy.Create(
            Guid.NewGuid(), 1, null, defaultDeadlineDays: 7, minAllowedDeadlineDays: 3,
            maxAllowedDeadlineDays: 30, allowPerOrderOverride: false, "Asia/Ho_Chi_Minh",
            T0, null, Guid.NewGuid(), T0, "INIT");

        Assert.Equal(7, lockedOverridePolicy.ResolveDays(null));
        Assert.Equal(7, lockedOverridePolicy.ResolveDays(7));
        Assert.Throws<SurveyDomainException>(() => lockedOverridePolicy.ResolveDays(10));

        var flexiblePolicy = ManagerFlightDeadlinePolicy.Create(
            Guid.NewGuid(), 2, lockedOverridePolicy.Id, defaultDeadlineDays: 7, minAllowedDeadlineDays: 3,
            maxAllowedDeadlineDays: 30, allowPerOrderOverride: true, "Asia/Ho_Chi_Minh",
            T0, null, Guid.NewGuid(), T0, "FLEX");

        Assert.Equal(14, flexiblePolicy.ResolveDays(14));
        Assert.Throws<SurveyDomainException>(() => flexiblePolicy.ResolveDays(2));
        Assert.Throws<SurveyDomainException>(() => flexiblePolicy.ResolveDays(31));
    }

    [Fact]
    public void CalculatorResolvesEndOfLocalDayInVietnamTimezoneAndExtendsAccurately()
    {
        var result = ManagerFlightDeadlineCalculator.Calculate(T0, 7, "Asia/Ho_Chi_Minh");

        // 2026-12-09 GMT+7 + 7 days = 2026-12-16 23:59:59.999999 +07:00 = 2026-12-16 16:59:59.999999 Z
        Assert.Equal(new DateOnly(2026, 12, 16), result.DeadlineLocalDate);
        Assert.Equal("Asia/Ho_Chi_Minh", result.TimeZoneId);
        Assert.Equal(2026, result.DeadlineAtUtc.Year);
        Assert.Equal(12, result.DeadlineAtUtc.Month);
        Assert.Equal(16, result.DeadlineAtUtc.Day);
        Assert.Equal(16, result.DeadlineAtUtc.Hour);
        Assert.Equal(59, result.DeadlineAtUtc.Minute);
        Assert.Equal(59, result.DeadlineAtUtc.Second);

        var extended = ManagerFlightDeadlineCalculator.Extend(result.DeadlineAtUtc, T0.AddDays(1), 3, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateOnly(2026, 12, 19), extended.DeadlineLocalDate);
        Assert.True(extended.DeadlineAtUtc > result.DeadlineAtUtc);
    }

    [Fact]
    public void AssignmentApplyApprovedDeadlineExtensionKeepsInitialDeadlineImmutable()
    {
        var initial = ManagerFlightDeadlineCalculator.Calculate(T0, 7, "Asia/Ho_Chi_Minh");
        var assignment = SurveyOrderManagerAssignment.CreateAssigned(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Assign order",
            T0,
            Guid.NewGuid(),
            7,
            initial.TimeZoneId);

        Assert.Null(assignment.CurrentFlightDeadlineAt);
        Assert.False(assignment.CanRequestExtension(T0));
        assignment.Accept(Guid.NewGuid(), null, T0);
        Assert.False(assignment.CanRequestExtension(T0));
        var nextSeason = T0.AddMonths(3);
        assignment.ScheduleFlightDeadline(nextSeason, T0);
        Assert.Equal(new DateOnly(2027, 3, 16), assignment.DeadlineLocalDate);
        Assert.False(assignment.CanRequestExtension(nextSeason.AddTicks(-1)));
        assignment.ClearFutureFlightDeadline(T0);
        Assert.Null(assignment.InitialFlightDeadlineAt);
        Assert.Null(assignment.CurrentFlightDeadlineAt);
        assignment.ScheduleFlightDeadline(T0, T0);
        Assert.True(assignment.CanRequestExtension(T0));

        var extended = ManagerFlightDeadlineCalculator.Extend(initial.DeadlineAtUtc, T0.AddDays(6), 5, "Asia/Ho_Chi_Minh");
        assignment.ApplyApprovedDeadlineExtension(extended.DeadlineAtUtc, extended.DeadlineLocalDate, 5, T0.AddDays(6));

        assignment.ClearFutureFlightDeadline(T0.AddDays(6));
        assignment.ScheduleFlightDeadline(nextSeason, T0.AddDays(6));
        Assert.Equal(initial.DeadlineAtUtc, assignment.InitialFlightDeadlineAt);
        Assert.Equal(extended.DeadlineAtUtc, assignment.CurrentFlightDeadlineAt);
        Assert.Equal(7, assignment.FlightDeadlineDays);
        Assert.Equal(extended.DeadlineLocalDate, assignment.DeadlineLocalDate);
    }

    [Fact]
    public void OverrunTransitionsAndOverdueCalculationAreEnforced()
    {
        var initial = ManagerFlightDeadlineCalculator.Calculate(T0, 3, "Asia/Ho_Chi_Minh");
        var overrun = ManagerFlightDeadlineOverrun.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            ManagerDeadlineOverrunKind.ExtensionRequest,
            ManagerDeadlineOverrunReasonCodes.WeatherAdverse,
            "Continuous heavy rain across all farm zones prevented safe flight.",
            "minio://agridrone/deadline-overrun-evidence/t1/o1/proof.pdf",
            "Weather bureau alert PDF",
            initial.DeadlineAtUtc,
            requestedExtensionDays: 4,
            Guid.NewGuid(),
            Guid.NewGuid(),
            initial.DeadlineAtUtc.AddHours(2));

        Assert.Equal(ManagerDeadlineOverrunReviewStatus.PendingAdminReview, overrun.ReviewStatus);
        Assert.Equal(120, overrun.OverdueDurationMinutes);

        var extended = ManagerFlightDeadlineCalculator.Extend(initial.DeadlineAtUtc, initial.DeadlineAtUtc.AddHours(3), 4, "Asia/Ho_Chi_Minh");
        overrun.Approve(Guid.NewGuid(), "Approved due to verified weather bulletin.", 4, extended.DeadlineAtUtc, initial.DeadlineAtUtc.AddHours(3));

        Assert.Equal(ManagerDeadlineOverrunReviewStatus.Approved, overrun.ReviewStatus);
        Assert.Equal(extended.DeadlineAtUtc, overrun.NewFlightDeadlineAt);
        Assert.Throws<SurveyDomainException>(() =>
            overrun.Reject(Guid.NewGuid(), "Cannot reject after approval", initial.DeadlineAtUtc.AddHours(4)));
    }
}
