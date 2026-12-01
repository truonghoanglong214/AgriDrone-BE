using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Persistence.Pagination;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class V3TenantOwnerSurveyOrderQueries(AgriDroneSchemaDbContext context, TimeProvider clock)
    : IV3TenantOwnerSurveyOrderQueries
{
    public async Task<PagedResult<V3TenantOwnerSurveyOrderItem>> GetPageAsync(
        Guid tenantId,
        SurveyOrderStatus? status,
        PagedRequest page,
        CancellationToken cancellationToken)
    {
        var orders = await SelectOrders(tenantId, status: status).ToPagedResultAsync(page, cancellationToken);
        var now = clock.GetUtcNow();
        return new PagedResult<V3TenantOwnerSurveyOrderItem>(
            orders.Items.Select(order => order.ToItem(now)).ToArray(),
            orders.PageNumber,
            orders.PageSize,
            orders.TotalCount);
    }

    public async Task<V3TenantOwnerSurveyOrderItem?> GetByIdAsync(
        Guid tenantId,
        Guid surveyOrderId,
        CancellationToken cancellationToken)
    {
        var order = await SelectOrders(tenantId, surveyOrderId: surveyOrderId).SingleOrDefaultAsync(cancellationToken);
        return order?.ToItem(clock.GetUtcNow());
    }

    private IQueryable<OwnerOrderProjection> SelectOrders(
        Guid tenantId,
        Guid? surveyOrderId = null,
        SurveyOrderStatus? status = null)
    {
        var scopedOrders = context.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.TenantId == tenantId && order.Scope == ContractScope.V3
                && (!surveyOrderId.HasValue || order.Id == surveyOrderId.Value)
                && (!status.HasValue || order.Status == status.Value));
        var currentAppointments = SystemManagerSurveyOrderQueries.SelectCurrentAppointments(scopedOrders);
        var snapshots = context.Set<SurveyOrderCommercialSnapshot>();
        var attempts = context.Set<CaptureAttempt>();

        return from order in scopedOrders
               join farm in context.Set<Farm>() on new { order.TenantId, order.FarmId }
                   equals new { farm.TenantId, FarmId = farm.Id }
               join service in context.Set<SurveyService>() on order.SurveyServiceId equals service.Id
               join appointment in currentAppointments on order.Id equals appointment.SurveyOrderId into appointments
               from currentAppointment in appointments.DefaultIfEmpty()
               join snapshot in snapshots on order.Id equals snapshot.SurveyOrderId into commercialSnapshots
               from commercial in commercialSnapshots.DefaultIfEmpty()
               where farm.DeletedAt == null && service.Scope == ContractScope.V3
               orderby order.CreatedAt descending, order.Id descending
               select new OwnerOrderProjection(
                   order.Id,
                   order.OrderNumber,
                   farm.Id,
                   farm.Name,
                   service.Code,
                   service.Name,
                   order.Status,
                   order.Version,
                   order.CreatedAt,
                   order.UpdatedAt,
                   currentAppointment == null
                       ? null
                       : new TenantOwnerCurrentAppointmentItem(
                           currentAppointment.Id,
                           currentAppointment.Purpose,
                           currentAppointment.ProposedStartAt,
                           currentAppointment.ProposedEndAt,
                           currentAppointment.Status,
                           currentAppointment.Version),
                   commercial == null ? null : (int?)commercial.OwnerCancellationCutoffHours,
                   order.LastOwnerConfirmedCaptureStartAt,
                   attempts.Any(attempt => attempt.OrderId == order.Id && attempt.StartedAt != null),
                   order.Appointments.Any(appointment => appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                       appointment.Status == SurveyAppointmentStatus.Confirmed),
                   order.Appointments
                       .Where(appointment => appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                           appointment.Status == SurveyAppointmentStatus.Proposed)
                       .OrderByDescending(appointment => appointment.RevisionNumber)
                       .ThenBy(appointment => appointment.Id)
                       .Select(appointment => (DateTimeOffset?)appointment.ProposedStartAt)
                       .FirstOrDefault());
    }

    private sealed record OwnerOrderProjection(
        Guid SurveyOrderId,
        string OrderNumber,
        Guid FarmId,
        string FarmName,
        string ServiceCode,
        string ServiceName,
        SurveyOrderStatus Status,
        uint OrderVersion,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        TenantOwnerCurrentAppointmentItem? CurrentAppointment,
        int? CutoffHours,
        DateTimeOffset? LastOwnerConfirmedCaptureStartAt,
        bool HasStartedCapture,
        bool HasConfirmedCaptureAppointment,
        DateTimeOffset? ProposedCaptureStartAt)
    {
        public V3TenantOwnerSurveyOrderItem ToItem(DateTimeOffset now)
        {
            var hours = CutoffHours.GetValueOrDefault();
            var deadline = OwnerCancellationDeadline.Calculate(LastOwnerConfirmedCaptureStartAt, hours);
            var proposedDeadline = OwnerCancellationDeadline.Calculate(ProposedCaptureStartAt, hours);
            var canCancelDirectly = CutoffHours.HasValue &&
                SurveyOrder.IsDirectOwnerCancellationStatus(Status) &&
                !HasStartedCapture &&
                (hours == 0 || !HasConfirmedCaptureAppointment || LastOwnerConfirmedCaptureStartAt.HasValue) &&
                (!deadline.HasValue || now < deadline.Value);

            return new V3TenantOwnerSurveyOrderItem(
                SurveyOrderId, OrderNumber, FarmId, FarmName, ServiceCode, ServiceName, Status, OrderVersion,
                CreatedAt, UpdatedAt, CurrentAppointment, canCancelDirectly, deadline, proposedDeadline);
        }
    }
}
