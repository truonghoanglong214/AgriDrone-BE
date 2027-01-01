using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class UpdateComboInferencePolicyCommandHandler(
    IComboInferencePolicyPersistence persistence,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<UpdateComboInferencePolicyCommand, Result<ComboInferencePolicyResponse>>
{
    private const double Tolerance = 1e-12;

    public async Task<Result<ComboInferencePolicyResponse>> Handle(
        UpdateComboInferencePolicyCommand request,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId || actorId == Guid.Empty)
        {
            return Result.Failure<ComboInferencePolicyResponse>(AppError.Unauthorized(
                "ComboInferencePolicy.Unauthorized",
                "Valid SystemAdmin actor is required."));
        }

        var trimmedVersion = request.PolicyVersion.Trim();

        return await persistence.ExecuteSerializableAsync(
            async (session, ct) =>
            {
                var activeModels = await session.ListTrackedActiveDiseaseModelsAsync(ct);

                if (activeModels.Count == 0)
                {
                    return Result.Failure<ComboInferencePolicyResponse>(AppError.NotFound(
                        "ComboInferencePolicy.ActiveModelNotFound",
                        "No active disease detection AI model was found."));
                }

                if (activeModels.Count > 1)
                {
                    return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                        "ComboInferencePolicy.MultipleActiveModels",
                        "Multiple active disease detection models exist; COMBO requires exactly one active model."));
                }

                var model = activeModels[0];
                if (model.Metrics.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                        "ComboInferencePolicy.InvalidModelMetrics",
                        "Active disease detection model metrics must be a JSON object."));
                }

                var currentPolicy = ComboInferencePolicyHelper.Read(model);
                var effectiveBoundaryThreshold = request.BoundaryReviewThresholdMeters
                    ?? currentPolicy?.BoundaryReviewThresholdMeters
                    ?? ComboInferencePolicyHelper.DefaultBoundaryReviewThresholdMeters;
                var effectiveMaxSnapDistance = request.MaxSnapDistanceMeters
                    ?? currentPolicy?.MaxSnapDistanceMeters
                    ?? ComboInferencePolicyHelper.DefaultMaxSnapDistanceMeters;
                var effectiveMatchingTolerance = request.MatchingToleranceMeters
                    ?? currentPolicy?.MatchingToleranceMeters
                    ?? ComboInferencePolicyHelper.DefaultMatchingToleranceMeters;
                var effectiveCrossTrackTolerance = request.CrossTrackToleranceMeters
                    ?? currentPolicy?.CrossTrackToleranceMeters
                    ?? ComboInferencePolicyHelper.DefaultCrossTrackToleranceMeters;
                var effectiveCameraOffset = request.CameraOffsetMeters
                    ?? currentPolicy?.CameraOffsetMeters
                    ?? ComboInferencePolicyHelper.DefaultCameraOffsetMeters;
                var effectiveCameraMountAngle = request.CameraMountAngleDeg
                    ?? currentPolicy?.CameraMountAngleDeg
                    ?? ComboInferencePolicyHelper.DefaultCameraMountAngleDeg;
                var effectiveTurnAngleThreshold = request.TurnAngleThresholdDeg
                    ?? currentPolicy?.TurnAngleThresholdDeg
                    ?? ComboInferencePolicyHelper.DefaultTurnAngleThresholdDeg;
                var effectiveRowProgressTolerance = request.RowProgressTolerance
                    ?? currentPolicy?.RowProgressTolerance
                    ?? ComboInferencePolicyHelper.DefaultRowProgressTolerance;
                var effectiveEnableDirectionalMatching = request.EnableDirectionalMatching
                    ?? currentPolicy?.EnableDirectionalMatching
                    ?? ComboInferencePolicyHelper.DefaultEnableDirectionalMatching;
                var effectivePreferTelemetryPosition = request.PreferTelemetryPosition
                    ?? currentPolicy?.PreferTelemetryPosition
                    ?? ComboInferencePolicyHelper.DefaultPreferTelemetryPosition;
                var effectiveTelemetryTimeOffset = request.TelemetryTimeOffsetSeconds
                    ?? currentPolicy?.TelemetryTimeOffsetSeconds
                    ?? ComboInferencePolicyHelper.DefaultTelemetryTimeOffsetSeconds;

                if (currentPolicy is not null)
                {
                    var sameValues =
                        Math.Abs(currentPolicy.Confidence - request.Confidence) < Tolerance &&
                        Math.Abs(currentPolicy.ClusterRadiusMeters - request.ClusterRadiusMeters) < Tolerance &&
                        Math.Abs(currentPolicy.BufferMeters - request.BufferMeters) < Tolerance &&
                        currentPolicy.MinClusterTrees == request.MinClusterTrees &&
                        Math.Abs(currentPolicy.BoundaryReviewThresholdMeters - effectiveBoundaryThreshold) < Tolerance &&
                        Math.Abs(currentPolicy.MaxSnapDistanceMeters - effectiveMaxSnapDistance) < Tolerance &&
                        Math.Abs(currentPolicy.MatchingToleranceMeters - effectiveMatchingTolerance) < Tolerance &&
                        Math.Abs(currentPolicy.CrossTrackToleranceMeters - effectiveCrossTrackTolerance) < Tolerance &&
                        Math.Abs(currentPolicy.CameraOffsetMeters - effectiveCameraOffset) < Tolerance &&
                        Math.Abs(currentPolicy.CameraMountAngleDeg - effectiveCameraMountAngle) < Tolerance &&
                        Math.Abs(currentPolicy.TurnAngleThresholdDeg - effectiveTurnAngleThreshold) < Tolerance &&
                        Math.Abs(currentPolicy.RowProgressTolerance - effectiveRowProgressTolerance) < Tolerance &&
                        currentPolicy.EnableDirectionalMatching == effectiveEnableDirectionalMatching &&
                        currentPolicy.PreferTelemetryPosition == effectivePreferTelemetryPosition &&
                        Math.Abs(currentPolicy.TelemetryTimeOffsetSeconds - effectiveTelemetryTimeOffset) < Tolerance;

                    if (sameValues && string.Equals(currentPolicy.Version, trimmedVersion, StringComparison.Ordinal))
                    {
                        return Result.Success(ComboInferencePolicyHelper.ToResponse(model, currentPolicy));
                    }

                    if (!sameValues && string.Equals(currentPolicy.Version, trimmedVersion, StringComparison.Ordinal))
                    {
                        return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                            "ComboInferencePolicy.VersionMustAdvance",
                            $"PolicyVersion '{trimmedVersion}' is already in use with different parameters. Specify a new PolicyVersion."));
                    }
                }

                if (await session.HasActiveDiseaseJobAsync(ct))
                {
                    return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                        "ComboInferencePolicy.DiseaseJobInProgress",
                        "Cannot update COMBO inference policy while a disease detection job is queued or running."));
                }

                var now = timeProvider.GetUtcNow().ToUniversalTime();
                using var updatedMetrics = ComboInferencePolicyHelper.BuildMetricsWithPolicy(
                    model.Metrics,
                    trimmedVersion,
                    request.Confidence,
                    request.ClusterRadiusMeters,
                    request.BufferMeters,
                    request.MinClusterTrees,
                    effectiveBoundaryThreshold,
                    effectiveMaxSnapDistance,
                    effectiveMatchingTolerance,
                    effectiveCrossTrackTolerance,
                    effectiveCameraOffset,
                    effectiveCameraMountAngle,
                    effectiveTurnAngleThreshold,
                    effectiveRowProgressTolerance,
                    effectiveEnableDirectionalMatching,
                    effectivePreferTelemetryPosition,
                    effectiveTelemetryTimeOffset);

                using var oldData = currentPolicy is null
                    ? null
                    : JsonSerializer.SerializeToDocument(new
                    {
                        version = currentPolicy.Version,
                        confidence = currentPolicy.Confidence,
                        clusterRadiusMeters = currentPolicy.ClusterRadiusMeters,
                        bufferMeters = currentPolicy.BufferMeters,
                        minClusterTrees = currentPolicy.MinClusterTrees,
                        boundaryReviewThresholdMeters = currentPolicy.BoundaryReviewThresholdMeters,
                        maxSnapDistanceMeters = currentPolicy.MaxSnapDistanceMeters,
                        matchingToleranceMeters = currentPolicy.MatchingToleranceMeters,
                        crossTrackToleranceMeters = currentPolicy.CrossTrackToleranceMeters,
                        cameraOffsetMeters = currentPolicy.CameraOffsetMeters,
                        cameraMountAngleDeg = currentPolicy.CameraMountAngleDeg,
                        turnAngleThresholdDeg = currentPolicy.TurnAngleThresholdDeg,
                        rowProgressTolerance = currentPolicy.RowProgressTolerance,
                        enableDirectionalMatching = currentPolicy.EnableDirectionalMatching,
                        preferTelemetryPosition = currentPolicy.PreferTelemetryPosition,
                        telemetryTimeOffsetSeconds = currentPolicy.TelemetryTimeOffsetSeconds
                    });

                using var newData = JsonSerializer.SerializeToDocument(new
                {
                    version = trimmedVersion,
                    confidence = request.Confidence,
                    clusterRadiusMeters = request.ClusterRadiusMeters,
                    bufferMeters = request.BufferMeters,
                    minClusterTrees = request.MinClusterTrees,
                    boundaryReviewThresholdMeters = effectiveBoundaryThreshold,
                    maxSnapDistanceMeters = effectiveMaxSnapDistance,
                    matchingToleranceMeters = effectiveMatchingTolerance,
                    crossTrackToleranceMeters = effectiveCrossTrackTolerance,
                    cameraOffsetMeters = effectiveCameraOffset,
                    cameraMountAngleDeg = effectiveCameraMountAngle,
                    turnAngleThresholdDeg = effectiveTurnAngleThreshold,
                    rowProgressTolerance = effectiveRowProgressTolerance,
                    enableDirectionalMatching = effectiveEnableDirectionalMatching,
                    preferTelemetryPosition = effectivePreferTelemetryPosition,
                    telemetryTimeOffsetSeconds = effectiveTelemetryTimeOffset
                });

                model.UpdateComboInferencePolicy(updatedMetrics, now);

                var correlationId = executionContext.CorrelationId != Guid.Empty
                    ? executionContext.CorrelationId
                    : Guid.CreateVersion7();

                await session.SaveAndAuditAsync(
                    model,
                    actorId,
                    correlationId,
                    oldData,
                    newData,
                    now,
                    ct);

                var updatedPolicy = new ComboInferencePolicy(
                    model.Id,
                    trimmedVersion,
                    request.Confidence,
                    request.ClusterRadiusMeters,
                    request.BufferMeters,
                    request.MinClusterTrees,
                    effectiveBoundaryThreshold,
                    effectiveMaxSnapDistance,
                    effectiveMatchingTolerance,
                    effectiveCrossTrackTolerance,
                    effectiveCameraOffset,
                    effectiveCameraMountAngle,
                    effectiveTurnAngleThreshold,
                    effectiveRowProgressTolerance,
                    effectiveEnableDirectionalMatching,
                    effectivePreferTelemetryPosition,
                    effectiveTelemetryTimeOffset);

                return Result.Success(ComboInferencePolicyHelper.ToResponse(model, updatedPolicy));
            },
            cancellationToken);
    }
}
