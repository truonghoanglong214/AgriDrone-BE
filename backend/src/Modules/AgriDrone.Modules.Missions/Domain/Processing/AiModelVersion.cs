using System.Text.Json;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Missions.Domain.Processing;

public sealed class AiModelVersion : Entity
{
    private AiModelVersion()
    {
    }

    public string ModelName { get; private set; } = null!;

    public string Version { get; private set; } = null!;

    public AiModelType ModelType { get; private set; }

    public string? ArtifactUri { get; private set; }

    public JsonDocument Metrics { get; private set; } = null!;

    public DateTimeOffset? TrainedAt { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public ICollection<AiThresholdProfile> ThresholdProfiles { get; private set; } = [];

    public ICollection<AiProcessingJob> ProcessingJobs { get; private set; } = [];

    public ICollection<MissionPlantObservation> PlantObservations { get; private set; } = [];

    public static AiModelVersion CreateMappingModel(
        Guid id,
        string modelName,
        string version,
        DateTimeOffset now)
    {
        DomainGuard.NotEmpty(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        DomainGuard.Utc(now);

        return new AiModelVersion
        {
            Id = id,
            ModelName = modelName.Trim(),
            Version = version.Trim(),
            ModelType = AiModelType.PlantDetection,
            Metrics = JsonDocument.Parse("{}"),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public static AiModelVersion CreateDiseaseDetectionModel(
        Guid id,
        string modelName,
        string version,
        JsonDocument metrics,
        DateTimeOffset now)
    {
        DomainGuard.NotEmpty(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(metrics);
        DomainGuard.Utc(now);

        return new AiModelVersion
        {
            Id = id,
            ModelName = modelName.Trim(),
            Version = version.Trim(),
            ModelType = AiModelType.DiseaseDetection,
            Metrics = JsonDocument.Parse(metrics.RootElement.GetRawText()),
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void UpdateComboInferencePolicy(
        JsonDocument updatedMetrics,
        DateTimeOffset updatedAt)
    {
        if (ModelType != AiModelType.DiseaseDetection)
        {
            throw new InvalidOperationException("Only disease detection models support COMBO inference policy.");
        }

        if (!IsActive)
        {
            throw new InvalidOperationException("Cannot update COMBO inference policy on an inactive model.");
        }

        ArgumentNullException.ThrowIfNull(updatedMetrics);
        if (updatedMetrics.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Model metrics must be a JSON object.", nameof(updatedMetrics));
        }

        DomainGuard.Utc(updatedAt);

        Metrics = JsonDocument.Parse(updatedMetrics.RootElement.GetRawText());
        UpdatedAt = updatedAt;
    }
}
