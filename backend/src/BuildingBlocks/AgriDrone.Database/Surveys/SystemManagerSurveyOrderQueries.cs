using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Persistence.Pagination;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SystemManagerSurveyOrderQueries(
    AgriDroneSchemaDbContext context,
    TimeProvider? timeProvider = null) : ISystemManagerSurveyOrderQueries
{
    private const int MaximumPageSize = 100;

    public async Task<PagedResult<SystemManagerSurveyOrderItem>?> GetAssignedAsync(
        Guid actorId,
        SystemManagerSurveyOrderFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(actorId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(filter);
        EnsureValidPage(page);

        var managerProfile = await context.Set<SystemManagerProfile>()
            .AsNoTracking()
            .Where(profile =>
                profile.UserId == actorId &&
                profile.User.Status == UserStatus.Active &&
                profile.Status == SystemManagerProfileStatus.Active)
            .Select(profile => new { profile.Id })
            .SingleOrDefaultAsync(cancellationToken);

        if (managerProfile is null)
        {
            return null;
        }

        var assignments = context.Set<FarmManagerAssignment>()
            .AsNoTracking()
            .Where(assignment =>
                assignment.SystemManagerProfileId == managerProfile.Id &&
                assignment.EndedAt == null);

        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var currentAppointments = SelectCurrentAppointments(context.Set<SurveyOrder>().AsNoTracking());
        var orders =
            from order in context.Set<SurveyOrder>().AsNoTracking()
            join surveyRequest in context.Set<SurveyRequest>().AsNoTracking()
                on order.SurveyRequestId equals surveyRequest.Id
            join farm in context.Set<Farm>().AsNoTracking()
                on new { order.TenantId, order.FarmId }
                equals new { farm.TenantId, FarmId = farm.Id }
            join service in context.Set<SurveyService>().AsNoTracking()
                on order.SurveyServiceId equals service.Id
            join appointment in currentAppointments
                on order.Id equals appointment.SurveyOrderId into appointments
            from currentAppointment in appointments.DefaultIfEmpty()
            join managerAssignment in context.Set<SurveyOrderManagerAssignment>().AsNoTracking()
                on order.CurrentManagerAssignmentId equals managerAssignment.Id into managerAssignments
            from currentManagerAssignment in managerAssignments.DefaultIfEmpty()
            where farm.DeletedAt == null &&
                (order.AssignedSystemManagerProfileId == managerProfile.Id ||
                 order.AssignedSystemManagerProfileId == null &&
                 assignments.Any(assignment => assignment.TenantId == order.TenantId && assignment.FarmId == order.FarmId))
            select new
            {
                Order = order,
                SurveyRequest = surveyRequest,
                Farm = farm,
                Service = service,
                CurrentAppointment = currentAppointment,
                ManagerAssignment = currentManagerAssignment
            };

        if (filter.Status.HasValue)
        {
            orders = orders.Where(row =>
                row.Order.Status == filter.Status.Value);
        }

        return await orders
            .OrderByDescending(row => row.Order.CreatedAt)
            .ThenByDescending(row => row.Order.Id)
            .Select(row => new SystemManagerSurveyOrderItem(
                row.Order.Id,
                row.Order.OrderNumber,
                row.Order.TenantId,
                row.Order.FarmId,
                row.Farm.Code,
                row.Farm.Name,
                row.Order.SurveyServiceId,
                row.Service.Code,
                row.Service.Name,
                row.Order.Status,
                row.Order.Version,
                row.Order.RequiresBaselineMapping,
                row.Order.FarmBoundaryVersionId,
                row.Order.BoundaryCaptureSessionId,
                (Guid?)null,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.Id,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.Version,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.Status,
                row.Order.CreatedAt,
                row.Order.UpdatedAt,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.Purpose,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.ProposedStartAt,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.ProposedEndAt,
                row.SurveyRequest.PreferredStartAt,
                row.SurveyRequest.PreferredEndAt,
                row.CurrentAppointment == null ? null : row.CurrentAppointment.RescheduleReason,
                row.ManagerAssignment == null ? null : (SurveyOrderManagerAssignmentStatus?)row.ManagerAssignment.Status,
                row.ManagerAssignment == null ? null : row.ManagerAssignment.AcceptedAt,
                row.ManagerAssignment == null ? null : row.ManagerAssignment.CheckedOutAt,
                row.ManagerAssignment == null ? null : row.ManagerAssignment.FlightDeadlineDays,
                row.ManagerAssignment == null ? null : row.ManagerAssignment.CurrentFlightDeadlineAt,
                row.ManagerAssignment != null &&
                row.ManagerAssignment.CurrentFlightDeadlineAt.HasValue &&
                now > row.ManagerAssignment.CurrentFlightDeadlineAt.Value,
                row.ManagerAssignment != null &&
                row.ManagerAssignment.Status == SurveyOrderManagerAssignmentStatus.Accepted &&
                (row.Order.Status == SurveyOrderStatus.AwaitingInputReview ||
                 row.Order.Status == SurveyOrderStatus.AwaitingProcessing ||
                 row.Order.Status == SurveyOrderStatus.Processing ||
                 row.Order.Status == SurveyOrderStatus.AwaitingSettlement ||
                 row.Order.Status == SurveyOrderStatus.Completed ||
                 row.Order.Status == SurveyOrderStatus.Cancelled) &&
                (!row.ManagerAssignment.CurrentFlightDeadlineAt.HasValue ||
                 now <= row.ManagerAssignment.CurrentFlightDeadlineAt.Value ||
                 context.Set<ManagerFlightDeadlineOverrun>().Any(ov =>
                     ov.AssignmentId == row.ManagerAssignment.Id &&
                     ov.Kind == ManagerDeadlineOverrunKind.OverrunExplanation &&
                     ov.DeadlineAtSubmissionUtc == row.ManagerAssignment.CurrentFlightDeadlineAt.Value &&
                     ov.ReviewStatus != ManagerDeadlineOverrunReviewStatus.Rejected)) &&
                !context.Set<CaptureAttempt>().Any(ca =>
                    ca.OrderId == row.Order.Id &&
                    (ca.Status == CaptureAttemptStatus.Planned ||
                     ca.Status == CaptureAttemptStatus.PreflightReady ||
                     ca.Status == CaptureAttemptStatus.InFlight ||
                     ca.Status == CaptureAttemptStatus.AwaitingUpload ||
                     ca.Status == CaptureAttemptStatus.ReflightRequired ||
                     ca.Status == CaptureAttemptStatus.FlightFailed))))
            .ToPagedResultAsync(page, cancellationToken);
    }

    // The active-appointment index allows one row per order and purpose.
    internal static IQueryable<SurveyAppointment> SelectCurrentAppointments(IQueryable<SurveyOrder> orders) =>
        from order in orders
        from appointment in order.Appointments
        where appointment.Purpose == (order.Scope == ContractScope.V3
            ? (order.Appointments.Any(item => item.Purpose == SurveyAppointmentPurpose.DiseaseCapture)
                ? SurveyAppointmentPurpose.DiseaseCapture
                : SurveyAppointmentPurpose.Capture)
            : (!order.RequiresBaselineMapping ||
               (order.PostFlightSettlement ? order.FarmBaseMapVersionId.HasValue : order.PricingConfirmedAt.HasValue)
                ? SurveyAppointmentPurpose.PaidService
                : SurveyAppointmentPurpose.BaselineMapping))
            && (appointment.Status == SurveyAppointmentStatus.Proposed ||
                appointment.Status == SurveyAppointmentStatus.Confirmed ||
                appointment.Status == SurveyAppointmentStatus.RescheduleRequested)
        select appointment;

    private static void EnsureValidPage(PagedRequest page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.PageNumber < 1 ||
            page.PageSize < 1 ||
            page.PageSize > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(page),
                $"Page number must be positive and page size must be between 1 and {MaximumPageSize}.");
        }
    }
}
