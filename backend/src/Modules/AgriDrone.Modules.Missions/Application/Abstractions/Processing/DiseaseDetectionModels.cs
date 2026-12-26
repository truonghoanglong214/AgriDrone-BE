namespace AgriDrone.Modules.Missions.Application.Abstractions.Processing;

/// <summary>
/// A single disease detection instance with GPS coordinates, cropped image and annotated image info.
/// </summary>
public sealed record DiseaseDetectionItem(
    string Id,
    int ClassId,
    string ClassName,
    double Lat,
    double Lon,
    double Confidence,
    double BboxX,
    double BboxY,
    double BboxW,
    double BboxH,
    string ImageName,
    string? CropImageUrl,
    string? AnnotatedImageUrl = null,
    // Khóa MinIO thật do detector trả về; ImageName chỉ là tên nội bộ img_XXXX nên không dùng để nối media.
    string? SourceStorageKey = null,
    string? AnnotatedStorageKey = null,
    string? CropStorageKey = null,
    string? AnnotatedSha256 = null,
    string? CropSha256 = null,
    DateTimeOffset? CapturedAt = null);

/// <summary>
/// Individual inference outcome for a single raw image input.
/// </summary>
public sealed record ImageInferenceOutcome(
    string StorageKey,
    string Status, // "SUCCESS" | "FAILED"
    string? ErrorMessage = null);

/// <summary>
/// General sourced guidance matched to suspected disease classes detected in this run.
/// </summary>
public sealed record DiseaseGuideItem(
    Guid GuidanceId,
    string Code,
    int VersionNumber,
    string SuspectedClassCode,
    string SourceTitle,
    string SourceReference,
    string GuidanceText);

/// <summary>
/// Tiến độ lượt nhận diện bệnh đang chạy, đọc từ AI service. Phase: DOWNLOADING | DETECTING | SAVING.
/// </summary>
public sealed record DiseaseDetectionProgress(
    string Phase,
    int ProcessedImages,
    int TotalImages);

/// <summary>
/// Result of running disease detection across mission photos.
/// </summary>
public sealed record DetectMissionDiseasesResult(
    bool IsSuccess,
    Guid MissionId,
    string ModelName,
    int TotalImagesScanned,
    int TotalDetections,
    IReadOnlyDictionary<string, int> DiseaseSummary,
    string? CsvDownloadUrl,
    IReadOnlyList<DiseaseDetectionItem> Detections,
    IReadOnlyList<string>? AnnotatedImageUrls = null,
    string? ErrorMessage = null,
    IReadOnlyList<ImageInferenceOutcome>? ImageOutcomes = null,
    Guid? JobId = null,
    int? SourceRevision = null,
    IReadOnlyList<DiseaseGuideItem>? Guides = null);
