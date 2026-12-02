using AgriDrone.IntegrationContracts.Health;

namespace AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;

public sealed record GeoPointDto(double Lat, double Lon);

public sealed record PlantLifecycleEventItemDto(
    Guid EventId,
    string ChangeType,
    string Source,
    string Summary,
    GeoPointDto? OldPosition,
    GeoPointDto? NewPosition,
    int? OldRow,
    int? NewRow,
    int? OldCol,
    int? NewCol,
    string? Notes,
    Guid? MissionId,
    string? MissionCode,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    Guid? FarmBaseMapVersionId = null,
    int? VersionNumber = null,
    Guid? PlantId = null,
    string? PlantCode = null);

public sealed record PlantLifecycleDiseaseFindingDto(
    Guid FindingId,
    string SuspectedClassCode,
    decimal Confidence,
    string? Uncertainty,
    IReadOnlyList<string> Limitations,
    DateTimeOffset ObservedAt,
    IReadOnlyList<Guid> EvidenceMediaIds,
    string? Notes = null,
    // Cùng thứ tự với EvidenceMediaIds, kèm loại ảnh để FE đặt tên (ảnh cắt / khoanh vùng / gốc).
    IReadOnlyList<EvidenceMediaReferenceV4>? EvidenceMedia = null);

public sealed record PlantLifecycleDiseaseVersionDto(
    Guid? FarmBaseMapVersionId,
    int? VersionNumber,
    Guid? SurveyOrderId,
    Guid? MissionId,
    string? MissionCode,
    string Scope,
    string ServiceCode,
    string AssessmentStatus,
    DateTimeOffset? RecordedAt,
    IReadOnlyList<PlantLifecycleDiseaseFindingDto> Findings);

public sealed record PlantLifecycleHistoryResponse(
    Guid PlantId,
    Guid FarmId,
    string PlantCode,
    GeoPointDto? CurrentLocation,
    int? CurrentRow,
    int? CurrentCol,
    string LifecycleStatus,
    Guid? CurrentMapVersionId,
    DateTimeOffset? MappedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PlantLifecycleEventItemDto> Timeline,
    IReadOnlyList<PlantLifecycleDiseaseVersionDto>? DiseaseHistory = null);

