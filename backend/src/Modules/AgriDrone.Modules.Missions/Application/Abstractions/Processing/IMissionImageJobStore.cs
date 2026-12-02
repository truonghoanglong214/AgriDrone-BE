using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Features.Processing;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Missions.Application.Abstractions.Processing;

internal static class MissionImageJobKinds
{
    public const string Tiling = "TILING";
    public const string Yolo = "YOLO";
    public const string Disease = "DISEASE";
}

internal sealed record MissionImageJob(
    Guid Id,
    Guid MissionId,
    Guid TenantId,
    Guid FarmId,
    string Kind,
    string Status,
    string Input,
    string? Output,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt)
{
    public T ReadInput<T>() where T : class => JsonSerializer.Deserialize<T>(Input)!;

    public MissionYoloJobResponse ToYoloResponse() => new(
        Id,
        MissionId,
        ReadInput<MissionYoloInput>().TilingJobId,
        Status,
        CreatedAt,
        StartedAt,
        CompletedAt,
        Output is null ? null : JsonSerializer.Deserialize<DetectMissionTreesResult>(Output),
        Error);

    public MissionDiseaseJobResponse ToDiseaseResponse() => new(
        Id,
        MissionId,
        Status,
        CreatedAt,
        StartedAt,
        CompletedAt,
        Output is null ? null : JsonSerializer.Deserialize<DetectMissionDiseasesResult>(Output),
        Error);

    public MissionTilingJobResponse ToResponse() => new(
        Id,
        MissionId,
        Status,
        CreatedAt,
        StartedAt,
        CompletedAt,
        ReadInput<MissionTilingInput>().PolygonGeoJson,
        Output is null ? null : JsonSerializer.Deserialize<SliceTilesResult>(Output),
        Error);
}

internal sealed record ProcessedGeoTiffSource(string StorageKey, string? Checksum);

internal interface IMissionImageJobStore
{
    Task<MissionImageJob?> FindAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        string kind,
        Guid? jobId,
        CancellationToken token);

    Task<MissionImageJob?> FindActiveAsync(
        Guid missionId,
        string kind,
        CancellationToken token);

    Task<bool> MatchesAsync(
        Guid id,
        string input,
        CancellationToken token);

    Task<int> InsertAsync(
        Guid id,
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        string kind,
        string input,
        DateTimeOffset now,
        CancellationToken token);

    Task<int> FinishAsync(
        Guid id,
        Guid runId,
        string? output,
        string? error,
        DateTimeOffset now,
        CancellationToken token);
}

internal interface IMissionImageJobTransaction
{
    Task<Result<T>> ExecuteInMissionLockAsync<T>(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken);

    Task<ProcessedGeoTiffSource?> FindLatestProcessedGeoTiffAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        string? requestedKey,
        CancellationToken cancellationToken);
}
