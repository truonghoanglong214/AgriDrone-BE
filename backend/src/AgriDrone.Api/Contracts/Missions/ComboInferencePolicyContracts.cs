using System.ComponentModel.DataAnnotations;

namespace AgriDrone.Api.Contracts.Missions;

public sealed record UpdateComboInferencePolicyRequest(
    [param: Required, StringLength(128, MinimumLength = 1)] string PolicyVersion,
    [param: Required, Range(0.0, 1.0)] double? Confidence,
    [param: Required, Range(0.0001, 1000.0)] double? ClusterRadiusMeters,
    [param: Required, Range(0.0001, 1000.0)] double? BufferMeters,
    [param: Required, Range(1, 1000)] int? MinClusterTrees,
    [param: Range(0.0001, 1000.0)] double? BoundaryReviewThresholdMeters = null,
    [param: Range(0.0001, 1000.0)] double? MaxSnapDistanceMeters = null,
    [param: Range(0.0001, 1000.0)] double? MatchingToleranceMeters = null,
    [param: Range(0.0001, 1000.0)] double? CrossTrackToleranceMeters = null,
    [param: Range(0.0, 50.0)] double? CameraOffsetMeters = null,
    [param: Range(-180.0, 180.0)] double? CameraMountAngleDeg = null,
    [param: Range(1.0, 90.0)] double? TurnAngleThresholdDeg = null,
    [param: Range(0.05, 1.0)] double? RowProgressTolerance = null,
    bool? EnableDirectionalMatching = null,
    bool? PreferTelemetryPosition = null,
    [param: Range(-30.0, 30.0)] double? TelemetryTimeOffsetSeconds = null);
