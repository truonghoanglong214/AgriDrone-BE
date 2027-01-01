using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Pagination;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

public interface ISystemManagerScheduleQueries
{
    Task<Result<PagedResult<ManagerAvailabilityBoardItem>>> GetManagerAvailabilityBoardAsync(
        ManagerAvailabilityBoardFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken = default);

    Task<Result<ManagerScheduleDetail>> GetManagerScheduleDetailAsync(
        Guid managerProfileId,
        CancellationToken cancellationToken = default);

    Task<Result<MyManagerScheduleView>> GetMyScheduleAsync(
        CancellationToken cancellationToken = default);
}

public sealed record ManagerAvailabilityBoardFilter(
    string? Availability = null,
    bool? OnlyAssignable = null,
    bool? HasOverdueDeadline = null,
    string? Search = null);

public sealed record ManagerAvailabilityBoardItem(
    Guid ManagerProfileId,
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    string ProfileStatus,
    string Availability,
    bool CanBeAssignedNewOrder,
    string? AssignmentBlockReason,
    ManagerActiveAssignmentScheduleItem? ActiveAssignment,
    IReadOnlyList<ManagerScheduledFlightSlot> UpcomingAppointments);

public sealed record ManagerActiveAssignmentScheduleItem(
    Guid AssignmentId,
    Guid OrderId,
    string OrderNumber,
    string TenantName,
    string FarmName,
    string ServiceCode,
    SurveyOrderStatus OrderStatus,
    SurveyOrderManagerAssignmentStatus AssignmentStatus,
    DateTimeOffset AssignedAt,
    DateTimeOffset? AcceptedAt,
    int? FlightDeadlineDays,
    DateTimeOffset? InitialFlightDeadlineAt,
    DateTimeOffset? CurrentFlightDeadlineAt,
    DateOnly? DeadlineLocalDate,
    string? DeadlineTimeZoneId,
    int? DaysRemaining,
    int OverdueDurationMinutes,
    bool IsOverdue,
    int PendingOverrunRequestCount,
    int ApprovedOverrunCount,
    bool CanCheckout,
    string? CheckoutBlockReason,
    DateTimeOffset? NextAppointmentStartAt,
    DateTimeOffset? NextAppointmentEndAt,
    SurveyAppointmentStatus? NextAppointmentStatus,
    DateTimeOffset? FlightDeadlineStartAt,
    bool CanRequestExtension);

public sealed record ManagerScheduledFlightSlot(
    Guid AppointmentId,
    Guid OrderId,
    string OrderNumber,
    SurveyAppointmentPurpose Purpose,
    SurveyAppointmentStatus Status,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record ManagerScheduleDetail(
    ManagerAvailabilityBoardItem Summary,
    IReadOnlyList<ManagerDeadlineOverrunView> ActiveAssignmentOverruns,
    IReadOnlyList<ManagerHistoricalAssignmentItem> RecentCompletedAssignments);

public sealed record ManagerHistoricalAssignmentItem(
    Guid AssignmentId,
    Guid OrderId,
    string OrderNumber,
    string FarmName,
    SurveyOrderManagerAssignmentStatus Status,
    DateTimeOffset AssignedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? CheckedOutAt,
    DateTimeOffset? ReleasedAt,
    DateTimeOffset? CurrentFlightDeadlineAt,
    bool WasOverdue);

public sealed record MyManagerScheduleView(
    Guid ManagerProfileId,
    string ProfileStatus,
    string Availability,
    ManagerActiveAssignmentScheduleItem? ActiveAssignment,
    IReadOnlyList<ManagerScheduledFlightSlot> UpcomingAppointments,
    IReadOnlyList<ManagerDeadlineOverrunView> ActiveAssignmentOverruns,
    IReadOnlyList<ManagerHistoricalAssignmentItem> RecentCompletedAssignments);
