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
    double MatchingToleranceMeters = ComboInferencePolicyHelper.DefaultMatchingToleranceMeters);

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
    double? MatchingToleranceMeters = null)
    : IRequest<Result<ComboInferencePolicyResponse>>;

internal static class ComboInferencePolicyHelper
{
    public const string PolicyPropertyName = "comboInferencePolicy";
    public const double DefaultBoundaryReviewThresholdMeters = 0.3;
    public const double DefaultMaxSnapDistanceMeters = 5.0;
    public const double DefaultMatchingToleranceMeters = 2.5;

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

        return new ComboInferencePolicy(
            model.Id,
            policyVersion.Trim(),
            confidence,
            radius,
            buffer,
            minClusterTrees,
            boundaryThreshold,
            maxSnapDistance,
            matchingTolerance);

        bool ReadNumber(string name, out double value)
        {
            value = 0;
            return policy.TryGetProperty(name, out var property) &&
                property.ValueKind == JsonValueKind.Number &&
                property.TryGetDouble(out value) &&
                double.IsFinite(value);
        }

        bool TryReadOptionalPositiveNumber(string name, double fallback, out double value)
        {
            value = fallback;
            if (!policy.TryGetProperty(name, out var property))
            {
                return true;
            }

            return property.ValueKind == JsonValueKind.Number &&
                property.TryGetDouble(out value) &&
                double.IsFinite(value) &&
                value is > 0 and <= 1000;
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
            MatchingToleranceMeters: policy.MatchingToleranceMeters);

    public static JsonDocument BuildMetricsWithPolicy(
        JsonDocument existingMetrics,
        string policyVersion,
        double confidence,
        double clusterRadiusMeters,
        double bufferMeters,
        int minClusterTrees,
        double boundaryReviewThresholdMeters,
        double maxSnapDistanceMeters,
        double matchingToleranceMeters)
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
