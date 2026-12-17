namespace AgriDrone.Api.Contracts.Surveys.Orders;

public sealed record BoundaryCaptureSampleApiResponse(
    Guid Id,
    Guid ClientOperationId,
    int SequenceNumber,
    decimal Latitude,
    decimal Longitude,
    decimal HorizontalAccuracyMeters,
    DateTimeOffset CapturedAt,
    DateTimeOffset ReceivedAt);

public sealed record BoundaryCaptureApiResponse(
    Guid SurveyOrderId,
    Guid SessionId,
    Guid StartOperationId,
    Guid FarmId,
    Guid AppointmentId,
    uint AppointmentVersion,
    Guid SystemManagerProfileId,
    Guid DroneId,
    string Status,
    Guid? FarmBoundaryVersionId,
    Guid? BaselineRoutePlanId,
    string OrderStatus,
    uint OrderVersion,
    uint SessionVersion,
    IReadOnlyCollection<BoundaryCaptureSampleApiResponse> Samples);
