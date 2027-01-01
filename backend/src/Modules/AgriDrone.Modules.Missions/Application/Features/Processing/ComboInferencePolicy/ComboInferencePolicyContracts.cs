using System.Text.Json;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

public sealed record ComboInferencePolicyResponse(
    Guid ModelId,
    string ModelName,
    string ModelVersion,
    string PolicyVersion,
    double Confidence,
    double ClusterRadiusMeters,
    double BufferMeters,
    int MinClusterTrees,
    DateTimeOffset UpdatedAt,
    double BoundaryReviewThresholdMeters = ComboInferencePolicyHelper.DefaultBoundaryReviewThresholdMeters,
    double MaxSnapDistanceMeters = ComboInferencePolicyHelper.DefaultMaxSnapDistanceMeters,
    double MatchingToleranceMeters = ComboInferencePolicyHelper.DefaultMatchingToleranceMeters,
    double CrossTrackToleranceMeters = ComboInferencePolicyHelper.DefaultCrossTrackToleranceMeters,
    double CameraOffsetMeters = ComboInferencePolicyHelper.DefaultCameraOffsetMeters,
    double CameraMountAngleDeg = ComboInferencePolicyHelper.DefaultCameraMountAngleDeg,
    double TurnAngleThresholdDeg = ComboInferencePolicyHelper.DefaultTurnAngleThresholdDeg,
    double RowProgressTolerance = ComboInferencePolicyHelper.DefaultRowProgressTolerance,
    bool EnableDirectionalMatching = ComboInferencePolicyHelper.DefaultEnableDirectionalMatching,
    bool PreferTelemetryPosition = ComboInferencePolicyHelper.DefaultPreferTelemetryPosition,
    double TelemetryTimeOffsetSeconds = ComboInferencePolicyHelper.DefaultTelemetryTimeOffsetSeconds);

public sealed record GetActiveComboInferencePolicyQuery()
    : IRequest<Result<ComboInferencePolicyResponse>>;

public sealed record UpdateComboInferencePolicyCommand(
    string PolicyVersion,
    double Confidence,
    double ClusterRadiusMeters,
    double BufferMeters,
    int MinClusterTrees,
    double? BoundaryReviewThresholdMeters = null,
    double? MaxSnapDistanceMeters = null,
    double? MatchingToleranceMeters = null,
    double? CrossTrackToleranceMeters = null,
    double? CameraOffsetMeters = null,
    double? CameraMountAngleDeg = null,
    double? TurnAngleThresholdDeg = null,
    double? RowProgressTolerance = null,
    bool? EnableDirectionalMatching = null,
    bool? PreferTelemetryPosition = null,
    double? TelemetryTimeOffsetSeconds = null)
    : IRequest<Result<ComboInferencePolicyResponse>>;

internal static class ComboInferencePolicyHelper
{
    public const string PolicyPropertyName = "comboInferencePolicy";
    public const double DefaultBoundaryReviewThresholdMeters = 0.3;
    public const double DefaultMaxSnapDistanceMeters = 5.0;
    public const double DefaultMatchingToleranceMeters = 2.5;
    public const double DefaultCrossTrackToleranceMeters = 1.2;
    public const double DefaultCameraOffsetMeters = 0.0;
    public const double DefaultCameraMountAngleDeg = -90.0;
    public const double DefaultTurnAngleThresholdDeg = 15.0;
    public const double DefaultRowProgressTolerance = 0.15;
    public const bool DefaultEnableDirectionalMatching = true;
    public const bool DefaultPreferTelemetryPosition = true;
    public const double DefaultTelemetryTimeOffsetSeconds = -4.5;

    public static ComboInferencePolicy? Read(AiModelVersion model)
    {
        var metrics = model.Metrics.RootElement;
        if (metrics.ValueKind != JsonValueKind.Object ||
            !metrics.TryGetProperty(PolicyPropertyName, out var policy) ||
            policy.ValueKind != JsonValueKind.Object ||
            !policy.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.String ||
            version.GetString() is not { Length: > 0 and <= 128 } policyVersion ||
            string.IsNullOrWhiteSpace(policyVersion) ||
            !ReadNumber("confidence", out var confidence) || confidence is < 0 or > 1 ||
            !ReadNumber("clusterRadiusMeters", out var radius) || radius <= 0 ||
            !ReadNumber("bufferMeters", out var buffer) || buffer <= 0)
        {
            return null;
        }

        var minClusterTrees = MissionDiseaseJobProcessor.DefaultMinClusterTrees;
        if (policy.TryGetProperty("minClusterTrees", out var minTreesProp))
        {
            if (minTreesProp.ValueKind != JsonValueKind.Number ||
                !minTreesProp.TryGetInt32(out minClusterTrees) ||
                minClusterTrees < 1)
            {
                return null;
            }
        }

        if (!TryReadOptionalPositiveNumber("boundaryReviewThresholdMeters", DefaultBoundaryReviewThresholdMeters, out var boundaryThreshold))
        {
            return null;
        }

        if (!TryReadOptionalPositiveNumber("maxSnapDistanceMeters", DefaultMaxSnapDistanceMeters, out var maxSnapDistance))
        {
            return null;
        }

        if (!TryReadOptionalPositiveNumber("matchingToleranceMeters", DefaultMatchingToleranceMeters, out var matchingTolerance))
        {
            return null;
        }

        if (!TryReadOptionalPositiveNumber("crossTrackToleranceMeters", DefaultCrossTrackToleranceMeters, out var crossTrackTolerance))
        {
            return null;
        }

        if (!TryReadOptionalRangeNumber("cameraOffsetMeters", DefaultCameraOffsetMeters, 0.0, 50.0, out var cameraOffsetMeters))
        {
            return null;
        }

        if (!TryReadOptionalRangeNumber("cameraMountAngleDeg", DefaultCameraMountAngleDeg, -180.0, 180.0, out var cameraMountAngleDeg))
        {
            return null;
        }

        if (!TryReadOptionalRangeNumber("turnAngleThresholdDeg", DefaultTurnAngleThresholdDeg, 1.0, 90.0, out var turnAngleThresholdDeg))
        {
            return null;
        }

        if (!TryReadOptionalRangeNumber("rowProgressTolerance", DefaultRowProgressTolerance, 0.05, 1.0, out var rowProgressTolerance))
        {
            return null;
        }

        var enableDirectionalMatching = DefaultEnableDirectionalMatching;
        if (policy.TryGetProperty("enableDirectionalMatching", out var enableDirProp))
        {
            if (enableDirProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            enableDirectionalMatching = enableDirProp.GetBoolean();
        }

        var preferTelemetryPosition = DefaultPreferTelemetryPosition;
        if (policy.TryGetProperty("preferTelemetryPosition", out var preferTelProp))
        {
            if (preferTelProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            preferTelemetryPosition = preferTelProp.GetBoolean();
        }

        if (!TryReadOptionalRangeNumber("telemetryTimeOffsetSeconds", DefaultTelemetryTimeOffsetSeconds, -30.0, 30.0, out var telemetryTimeOffsetSeconds))
        {
            return null;
        }

        return new ComboInferencePolicy(
            model.Id,
            policyVersion.Trim(),
            confidence,
            radius,
            buffer,
            minClusterTrees,
            boundaryThreshold,
            maxSnapDistance,
            matchingTolerance,
            crossTrackTolerance,
            cameraOffsetMeters,
            cameraMountAngleDeg,
            turnAngleThresholdDeg,
            rowProgressTolerance,
            enableDirectionalMatching,
            preferTelemetryPosition,
            telemetryTimeOffsetSeconds);

        bool ReadNumber(string name, out double value)
        {
            value = 0;
            return policy.TryGetProperty(name, out var property) &&
                property.ValueKind == JsonValueKind.Number &&
                property.TryGetDouble(out value) &&
                double.IsFinite(value);
        }

        bool TryReadOptionalPositiveNumber(string name, double fallback, out double value) =>
            TryReadOptionalRangeNumber(name, fallback, double.Epsilon, 1000.0, out value);

        bool TryReadOptionalRangeNumber(string name, double fallback, double minInclusive, double maxInclusive, out double value)
        {
            value = fallback;
            if (!policy.TryGetProperty(name, out var property))
            {
                return true;
            }

            return property.ValueKind == JsonValueKind.Number &&
                property.TryGetDouble(out value) &&
                double.IsFinite(value) &&
                value >= minInclusive &&
                value <= maxInclusive;
        }
    }

    public static ComboInferencePolicyResponse ToResponse(
        AiModelVersion model,
        ComboInferencePolicy policy) =>
        new(
            ModelId: model.Id,
            ModelName: model.ModelName,
            ModelVersion: model.Version,
            PolicyVersion: policy.Version,
            Confidence: policy.Confidence,
            ClusterRadiusMeters: policy.ClusterRadiusMeters,
            BufferMeters: policy.BufferMeters,
            MinClusterTrees: policy.MinClusterTrees,
            UpdatedAt: model.UpdatedAt,
            BoundaryReviewThresholdMeters: policy.BoundaryReviewThresholdMeters,
            MaxSnapDistanceMeters: policy.MaxSnapDistanceMeters,
            MatchingToleranceMeters: policy.MatchingToleranceMeters,
            CrossTrackToleranceMeters: policy.CrossTrackToleranceMeters,
            CameraOffsetMeters: policy.CameraOffsetMeters,
            CameraMountAngleDeg: policy.CameraMountAngleDeg,
            TurnAngleThresholdDeg: policy.TurnAngleThresholdDeg,
            RowProgressTolerance: policy.RowProgressTolerance,
            EnableDirectionalMatching: policy.EnableDirectionalMatching,
            PreferTelemetryPosition: policy.PreferTelemetryPosition,
            TelemetryTimeOffsetSeconds: policy.TelemetryTimeOffsetSeconds);

    public static JsonDocument BuildMetricsWithPolicy(
        JsonDocument existingMetrics,
        string policyVersion,
        double confidence,
        double clusterRadiusMeters,
        double bufferMeters,
        int minClusterTrees,
        double boundaryReviewThresholdMeters,
        double maxSnapDistanceMeters,
        double matchingToleranceMeters,
        double crossTrackToleranceMeters = DefaultCrossTrackToleranceMeters,
        double cameraOffsetMeters = DefaultCameraOffsetMeters,
        double cameraMountAngleDeg = DefaultCameraMountAngleDeg,
        double turnAngleThresholdDeg = DefaultTurnAngleThresholdDeg,
        double rowProgressTolerance = DefaultRowProgressTolerance,
        bool enableDirectionalMatching = DefaultEnableDirectionalMatching,
        bool preferTelemetryPosition = DefaultPreferTelemetryPosition,
        double telemetryTimeOffsetSeconds = DefaultTelemetryTimeOffsetSeconds)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();

            if (existingMetrics.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in existingMetrics.RootElement.EnumerateObject())
                {
                    if (!string.Equals(property.Name, PolicyPropertyName, StringComparison.Ordinal))
                    {
                        property.WriteTo(writer);
                    }
                }
            }

            writer.WriteStartObject(PolicyPropertyName);
            writer.WriteString("version", policyVersion);
            writer.WriteNumber("confidence", confidence);
            writer.WriteNumber("clusterRadiusMeters", clusterRadiusMeters);
            writer.WriteNumber("bufferMeters", bufferMeters);
            writer.WriteNumber("minClusterTrees", minClusterTrees);
            writer.WriteNumber("boundaryReviewThresholdMeters", boundaryReviewThresholdMeters);
            writer.WriteNumber("maxSnapDistanceMeters", maxSnapDistanceMeters);
            writer.WriteNumber("matchingToleranceMeters", matchingToleranceMeters);
            writer.WriteNumber("crossTrackToleranceMeters", crossTrackToleranceMeters);
            writer.WriteNumber("cameraOffsetMeters", cameraOffsetMeters);
            writer.WriteNumber("cameraMountAngleDeg", cameraMountAngleDeg);
            writer.WriteNumber("turnAngleThresholdDeg", turnAngleThresholdDeg);
            writer.WriteNumber("rowProgressTolerance", rowProgressTolerance);
            writer.WriteBoolean("enableDirectionalMatching", enableDirectionalMatching);
            writer.WriteBoolean("preferTelemetryPosition", preferTelemetryPosition);
            writer.WriteNumber("telemetryTimeOffsetSeconds", telemetryTimeOffsetSeconds);
            writer.WriteEndObject();

            writer.WriteEndObject();
        }

        return JsonDocument.Parse(stream.ToArray());
    }

    public static decimal? TryReadJobBoundaryReviewThresholdMeters(JsonDocument? inputManifest)
    {
        if (inputManifest is null ||
            inputManifest.RootElement.ValueKind != JsonValueKind.Object ||
            !inputManifest.RootElement.TryGetProperty("InferencePolicy", out var policy) ||
            policy.ValueKind != JsonValueKind.Object ||
            !policy.TryGetProperty("BoundaryReviewThresholdMeters", out var prop) ||
            prop.ValueKind != JsonValueKind.Number ||
            !prop.TryGetDouble(out var raw) ||
            !double.IsFinite(raw) ||
            raw is <= 0 or > 1000)
        {
            return null;
        }

        return Convert.ToDecimal(Math.Round(raw, 4, MidpointRounding.AwayFromZero));
    }
}
