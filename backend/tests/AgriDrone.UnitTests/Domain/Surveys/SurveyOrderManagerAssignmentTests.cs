using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Domain.Surveys;

public sealed class SurveyOrderManagerAssignmentTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StateMachineTransitionMatrixEnforcesValidLifecycles()
    {
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Assigned,
            SurveyOrderManagerAssignmentStatus.Accepted));
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Assigned,
            SurveyOrderManagerAssignmentStatus.Rejected));
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Assigned,
            SurveyOrderManagerAssignmentStatus.Reassigned));
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Assigned,
            SurveyOrderManagerAssignmentStatus.Cancelled));

        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Accepted,
            SurveyOrderManagerAssignmentStatus.CheckedOut));
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Accepted,
            SurveyOrderManagerAssignmentStatus.Reassigned));
        Assert.True(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Accepted,
            SurveyOrderManagerAssignmentStatus.Cancelled));

        Assert.False(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Assigned,
            SurveyOrderManagerAssignmentStatus.CheckedOut));
        Assert.False(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Accepted,
            SurveyOrderManagerAssignmentStatus.Rejected));
        Assert.False(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.CheckedOut,
            SurveyOrderManagerAssignmentStatus.Accepted));
        Assert.False(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Rejected,
            SurveyOrderManagerAssignmentStatus.Accepted));
        Assert.False(SurveyOrderManagerAssignment.CanTransition(
            SurveyOrderManagerAssignmentStatus.Cancelled,
            SurveyOrderManagerAssignmentStatus.CheckedOut));
    }

    [Fact]
    public void AcceptThenCheckoutLifecyclePopulatesAuditTimestampsAndReleasesActiveState()
    {
        var assignment = CreateAssigned();
        Assert.True(assignment.IsActive);

        var acceptOp = Guid.NewGuid();
        var acceptedAt = Now.AddMinutes(5);
        assignment.Accept(acceptOp, "Đã nhận đơn và kiểm tra thiết bị", acceptedAt);

        Assert.Equal(SurveyOrderManagerAssignmentStatus.Accepted, assignment.Status);
        Assert.Equal(acceptOp, assignment.AcceptOperationId);
        Assert.Equal("Đã nhận đơn và kiểm tra thiết bị", assignment.AcceptNote);
        Assert.Equal(acceptedAt, assignment.AcceptedAt);
        Assert.True(assignment.IsActive);

        var checkoutOp = Guid.NewGuid();
        var checkedOutAt = Now.AddHours(3);
        assignment.CheckOut(checkoutOp, "Đã bay và đóng gói ảnh xong", checkedOutAt);

        Assert.Equal(SurveyOrderManagerAssignmentStatus.CheckedOut, assignment.Status);
        Assert.Equal(checkoutOp, assignment.CheckoutOperationId);
        Assert.Equal("Đã bay và đóng gói ảnh xong", assignment.CheckoutNote);
        Assert.Equal(checkedOutAt, assignment.CheckedOutAt);
        Assert.Equal(checkedOutAt, assignment.ReleasedAt);
        Assert.False(assignment.IsActive);
    }

    [Fact]
    public void CannotDeclineAfterAcceptAndCannotCheckoutBeforeAccept()
    {
        var beforeAccept = CreateAssigned();
        var exCheckout = Assert.Throws<SurveyDomainException>(() =>
            beforeAccept.CheckOut(Guid.NewGuid(), null, Now.AddMinutes(1)));
        Assert.Equal("SurveyOrderManagerAssignment.InvalidTransition", exCheckout.Code);

        beforeAccept.Accept(Guid.NewGuid(), null, Now.AddMinutes(1));
        var exDecline = Assert.Throws<SurveyDomainException>(() =>
            beforeAccept.Decline(Guid.NewGuid(), "Không kịp lịch", Now.AddMinutes(2)));
        Assert.Equal("SurveyOrderManagerAssignment.InvalidTransition", exDecline.Code);
    }

    [Fact]
    public void DeclineReassignAndCancelReleaseActiveAssignment()
    {
        var declined = CreateAssigned();
        var declineOp = Guid.NewGuid();
        declined.Decline(declineOp, "Kẹt lịch bảo trì drone", Now.AddMinutes(10));
        Assert.Equal(SurveyOrderManagerAssignmentStatus.Rejected, declined.Status);
        Assert.Equal(declineOp, declined.RejectOperationId);
        Assert.Equal("Kẹt lịch bảo trì drone", declined.RejectionReason);
        Assert.False(declined.IsActive);

        var reassigned = CreateAssigned();
        reassigned.Accept(Guid.NewGuid(), null, Now.AddMinutes(1));
        reassigned.MarkReassigned("Admin điều phối lại", Now.AddMinutes(20));
        Assert.Equal(SurveyOrderManagerAssignmentStatus.Reassigned, reassigned.Status);
        Assert.False(reassigned.IsActive);

        var cancelled = CreateAssigned();
        cancelled.MarkCancelled("Khách hàng hủy đơn", Now.AddMinutes(30));
        Assert.Equal(SurveyOrderManagerAssignmentStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.IsActive);
    }

    [Fact]
    public void BusyAvailabilityBlocksAssignmentAllowsOperationAndOnlyReleasesWhenBusy()
    {
        var profile = SystemManagerProfile.Create(Guid.NewGuid(), Now);
        profile.Activate(Now, profile.Version);
        profile.UpdateAvailability(SystemManagerAvailabilityStatus.Available, Now, profile.Version);

        Assert.Throws<InvalidOperationException>(() =>
            profile.UpdateAvailability(SystemManagerAvailabilityStatus.Busy, Now.AddMinutes(1), profile.Version));

        profile.MarkBusy(Now.AddMinutes(1));
        Assert.Equal(SystemManagerAvailabilityStatus.Busy, profile.Availability);
        Assert.False(profile.CanBeAssigned(Now.AddMinutes(1)));
        Assert.True(profile.CanOperate(Now.AddMinutes(1)));

        profile.ReleaseBusyToAvailable(Now.AddMinutes(2));
        Assert.Equal(SystemManagerAvailabilityStatus.Available, profile.Availability);
        Assert.True(profile.CanBeAssigned(Now.AddMinutes(2)));

        // Unavailable and Suspended must never flip to Available via ReleaseBusyToAvailable.
        profile.UpdateAvailability(SystemManagerAvailabilityStatus.Unavailable, Now.AddMinutes(3), profile.Version);
        profile.ReleaseBusyToAvailable(Now.AddMinutes(4));
        Assert.Equal(SystemManagerAvailabilityStatus.Unavailable, profile.Availability);

        profile.Suspend(Now.AddMinutes(5), profile.Version);
        profile.ReleaseBusyToAvailable(Now.AddMinutes(6));
        Assert.Equal(SystemManagerProfileStatus.Suspended, profile.Status);
        Assert.Equal(SystemManagerAvailabilityStatus.Unavailable, profile.Availability);
    }

    private static SurveyOrderManagerAssignment CreateAssigned()
    {
        var deadline = ManagerFlightDeadlineCalculator.Calculate(Now, 7, "Asia/Ho_Chi_Minh");
        return SurveyOrderManagerAssignment.CreateAssigned(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Assigned on survey request approval",
            Now,
            Guid.NewGuid(),
            7,
            deadline.DeadlineAtUtc,
            deadline.DeadlineLocalDate,
            deadline.TimeZoneId);
    }
}
