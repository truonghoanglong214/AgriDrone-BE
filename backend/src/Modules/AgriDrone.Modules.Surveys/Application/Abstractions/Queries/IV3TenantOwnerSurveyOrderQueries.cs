using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Pagination;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

public interface IV3TenantOwnerSurveyOrderQueries
{
    Task<PagedResult<V3TenantOwnerSurveyOrderItem>> GetPageAsync(
        Guid tenantId,
        SurveyOrderStatus? status,
        PagedRequest page,
        CancellationToken cancellationToken);

    Task<V3TenantOwnerSurveyOrderItem?> GetByIdAsync(
        Guid tenantId,
        Guid surveyOrderId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<V3OrderFlightItem>?> GetFlightsAsync(
        Guid tenantId,
        Guid surveyOrderId,
        CancellationToken cancellationToken);
}

public sealed record V3OrderFlightItem(
    Guid CaptureAttemptId,
    int AttemptIndex,
    string FlightType,
    string BaseFlightType,
    bool IsReflight,
    bool IsFreeReflight,
    string? ReflightTriggerStatus,
    string Status,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt);

public sealed record V3TenantOwnerSurveyOrderItem(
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
    bool CanCancelDirectly,
    DateTimeOffset? CancellationDeadlineAt,
    DateTimeOffset? ProposedAppointmentCancellationDeadlineAt,
    string? RequestKind = null,
    int FlightCount = 0,
    int CompletedFlightCount = 0,
    decimal? PricePerPole = null,
    decimal? MappingPricePerPole = null,
    decimal? PlantHealthPricePerPole = null,
    decimal? DepositAmount = null,
    string Currency = "VND",
    decimal? InvoiceTotalAmount = null,
    decimal PaidAmount = 0m,
    decimal? DueAmount = null,
    Guid? PricingConfigId = null,
    int? PricingConfigVersion = null,
    decimal? DistanceKm = null,
    string? DistanceSource = null,
    decimal? MinimumTripFee = null,
    decimal? TravelFee = null,
    decimal? DepositServicePart = null);
