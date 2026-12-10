using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Pagination;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

public interface ISystemManagerSurveyOrderQueries
{
    Task<PagedResult<SystemManagerSurveyOrderItem>?> GetAssignedAsync(
        Guid actorId,
        SystemManagerSurveyOrderFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken = default);
}

public sealed record SystemManagerSurveyOrderFilter(
    SurveyOrderStatus? Status = null);

public sealed record SystemManagerSurveyOrderItem(
    Guid SurveyOrderId,
    string OrderNumber,
    Guid TenantId,
    Guid FarmId,
    string FarmCode,
    string FarmName,
    Guid SurveyServiceId,
    string SurveyServiceCode,
    string SurveyServiceName,
    SurveyOrderStatus Status,
    uint OrderVersion,
    bool RequiresBaselineMapping,
    Guid? FarmBoundaryVersionId,
    Guid? BoundaryCaptureSessionId,
    Guid? BaselineRoutePlanId,
    Guid? CurrentAppointmentId,
    uint? CurrentAppointmentVersion,
    SurveyAppointmentStatus? CurrentAppointmentStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    SurveyAppointmentPurpose? CurrentAppointmentPurpose = null,
    DateTimeOffset? CurrentAppointmentStartAt = null,
    DateTimeOffset? CurrentAppointmentEndAt = null,
    DateTimeOffset? PreferredStartAt = null,
    DateTimeOffset? PreferredEndAt = null,
    string? CurrentAppointmentRescheduleReason = null,
    SurveyOrderManagerAssignmentStatus? AssignmentStatus = null,
    DateTimeOffset? AcceptedAt = null,
    DateTimeOffset? CheckedOutAt = null,
    int? FlightDeadlineDays = null,
    DateTimeOffset? CurrentFlightDeadlineAt = null,
    bool IsDeadlineOverdue = false,
    bool CanCheckout = false);

public sealed record TenantOwnerCurrentAppointmentItem(
    Guid AppointmentId,
    SurveyAppointmentPurpose Purpose,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    SurveyAppointmentStatus Status,
    uint AppointmentVersion,
    string? FlightType = null);
