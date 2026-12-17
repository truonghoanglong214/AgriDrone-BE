using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Features.BoundaryCapture;

public sealed record BoundaryCaptureSampleResponse(
    Guid Id,
    Guid ClientOperationId,
    int SequenceNumber,
    decimal Latitude,
    decimal Longitude,
    decimal HorizontalAccuracyMeters,
    DateTimeOffset CapturedAt,
    DateTimeOffset ReceivedAt);

public sealed record BoundaryCaptureResponse(
    Guid SurveyOrderId,
    Guid SessionId,
    Guid StartOperationId,
    Guid FarmId,
    Guid AppointmentId,
    uint AppointmentVersion,
    Guid SystemManagerProfileId,
    Guid DroneId,
    BoundaryCaptureSessionStatus Status,
    Guid? FarmBoundaryVersionId,
    Guid? BaselineRoutePlanId,
    SurveyOrderStatus OrderStatus,
    uint OrderVersion,
    uint SessionVersion,
    IReadOnlyCollection<BoundaryCaptureSampleResponse> Samples);
