using System.Linq.Expressions;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Application.Features.Media;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using AgriDrone.SharedInfrastructure.Persistence.Pagination;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Queries;

internal sealed class MissionMediaQueries(MissionsDbContext dbContext) : IMissionMediaQueries
{
    private static readonly Expression<Func<MissionMedia, MissionMediaResponse>> Projection =
        item => new MissionMediaResponse(
            item.MediaId, item.MissionId, item.Media.MediaType, item.MediaRole,
            item.Media.MimeType, item.Media.FileSizeBytes, item.Media.Checksum,
            item.Media.WidthPx, item.Media.HeightPx, item.Media.DurationMs,
            item.CapturedAt, item.TelemetryTimeOffsetMs, item.CaptureClockSource, item.CreatedAt);

    public Task<bool> MissionExistsAsync(
        Guid tenantId, Guid farmId, Guid missionId, CancellationToken cancellationToken) =>
        dbContext.DroneMissions.AsNoTracking().AnyAsync(
            mission => mission.Id == missionId &&
                mission.TenantId == tenantId && mission.FarmId == farmId,
            cancellationToken);

    public Task<PagedResult<MissionMediaResponse>> GetPageAsync(
        Guid tenantId, Guid farmId, Guid missionId, PagedRequest page,
        MediaType? mediaType, MissionMediaRole? mediaRole, CancellationToken cancellationToken)
    {
        var query = ScopedMedia(tenantId, farmId, missionId)
            .Where(item => item.Mission.UploadRevisionId == Guid.Empty ||
                (item.MediaRole != MissionMediaRole.RawImage && item.MediaRole != MissionMediaRole.RawVideo) ||
                dbContext.MediaUploadSessions.Any(session => session.MissionId == missionId &&
                    session.TenantId == tenantId && session.FarmId == farmId && session.MediaAssetId == item.MediaId &&
                    session.UploadRevisionId == item.Mission.UploadRevisionId && session.Status == MediaUploadSessionStatus.Completed));
        if (mediaType.HasValue)
            query = query.Where(item => item.Media.MediaType == mediaType.Value);
        if (mediaRole.HasValue)
            query = query.Where(item => item.MediaRole == mediaRole.Value);

        return query.OrderBy(item => item.CapturedAt)
            .ThenBy(item => item.Media.StorageKey)
            .ThenBy(item => item.CreatedAt)
            .Select(Projection).ToPagedResultAsync(page, cancellationToken);
    }

    public Task<MissionMediaResponse?> GetDetailsAsync(
        Guid tenantId, Guid farmId, Guid missionId, Guid mediaId, CancellationToken cancellationToken) =>
        ScopedMedia(tenantId, farmId, missionId).Where(item => item.MediaId == mediaId)
            .Select(Projection).SingleOrDefaultAsync(cancellationToken);

    public Task<string?> GetDownloadSourceAsync(
        Guid tenantId, Guid farmId, Guid missionId, Guid mediaId, CancellationToken cancellationToken) =>
        ScopedMedia(tenantId, farmId, missionId).Where(item => item.MediaId == mediaId)
            .Select(item => (string?)item.Media.Url).SingleOrDefaultAsync(cancellationToken);

    public Task<Dictionary<Guid, string>> GetActiveFarmMediaSourcesAsync(
        Guid farmId, IReadOnlyCollection<Guid> mediaIds, CancellationToken cancellationToken) =>
        dbContext.MediaAssets.AsNoTracking()
            .Where(media => mediaIds.Contains(media.Id)
                && media.FarmId == farmId
                && media.StorageStatus == MediaStorageStatus.Active)
            .Select(media => new { media.Id, media.Url })
            .ToDictionaryAsync(media => media.Id, media => media.Url, cancellationToken);

    public Task<List<MissionMedia>> ListRawImagesForProcessingAsync(Guid missionId, CancellationToken cancellationToken) =>
        dbContext.MissionMedia
            .Include(link => link.Media)
            .AsNoTracking()
            .Where(link => link.MissionId == missionId && link.MediaRole == MissionMediaRole.RawImage)
            .OrderBy(link => link.CapturedAt)
            .ThenBy(link => link.Media.StorageKey)
            .ThenBy(link => link.CreatedAt)
            .ThenBy(link => link.MediaId)
            .ToListAsync(cancellationToken);

    public Task<List<MissionTelemetryPointItem>> ListTelemetryPointsForGeotagAsync(
        Guid missionId,
        CancellationToken cancellationToken) =>
        dbContext.MissionTelemetryPoints
            .AsNoTracking()
            .Where(point => point.MissionId == missionId)
            .OrderBy(point => point.RecordedAt)
            .Select(point => new MissionTelemetryPointItem(
                point.RecordedAt,
                point.Location.Y,
                point.Location.X,
                (double)(point.AltitudeM ?? 0m)))
            .ToListAsync(cancellationToken);

    public Task<MissionMedia?> FindProcessedImageAsync(Guid missionId, string mimeType, CancellationToken cancellationToken) =>
        dbContext.MissionMedia
            .Include(link => link.Media)
            .AsNoTracking()
            .FirstOrDefaultAsync(link => link.MissionId == missionId &&
                link.MediaRole == MissionMediaRole.ProcessedImage && link.Media.MimeType == mimeType, cancellationToken);

    private IQueryable<MissionMedia> ScopedMedia(Guid tenantId, Guid farmId, Guid missionId) =>
        VisibleMedia(dbContext.MissionMedia.AsNoTracking(), tenantId, farmId, missionId);

    internal static IQueryable<MissionMedia> VisibleMedia(
        IQueryable<MissionMedia> source, Guid tenantId, Guid farmId, Guid missionId) =>
        source.Where(item =>
            item.MissionId == missionId &&
            item.Mission.TenantId == tenantId && item.Mission.FarmId == farmId &&
            item.Media.TenantId == tenantId && item.Media.FarmId == farmId &&
            item.Media.StorageStatus == MediaStorageStatus.Active &&
            item.Media.DeletedAt == null && item.Media.DeletionRequestedAt == null);
}
