using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Repositories;

internal sealed class MediaUploadSessionRepository(
    MissionsDbContext dbContext)
    : IMediaUploadSessionRepository
{
    public Task<MediaUploadSession?> GetByIdAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        return dbContext.MediaUploadSessions
            .SingleOrDefaultAsync(
                session =>
                    session.Id == sessionId &&
                    session.TenantId == tenantId &&
                    session.FarmId == farmId &&
                    session.MissionId == missionId,
                cancellationToken);
    }

    public Task<MediaUploadSession?> GetByOperationIdAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid operationId,
        CancellationToken cancellationToken = default)
    {
        return dbContext.MediaUploadSessions
            .SingleOrDefaultAsync(
                session =>
                    session.OperationId == operationId &&
                    session.TenantId == tenantId &&
                    session.FarmId == farmId &&
                    session.MissionId == missionId,
                cancellationToken);
    }

    public Task<List<MediaUploadSession>> ListForMissionAsync(
        Guid missionId, IReadOnlyCollection<Guid>? mediaIds, CancellationToken cancellationToken)
    {
        var sessions = dbContext.MediaUploadSessions.Where(session => session.MissionId == missionId);
        if (mediaIds is not null)
        {
            sessions = sessions.Where(session => mediaIds.Contains(session.MediaAssetId));
        }

        return sessions.ToListAsync(cancellationToken);
    }

    public void Add(MediaUploadSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        dbContext.MediaUploadSessions.Add(session);
    }

    public void RemoveRange(IReadOnlyCollection<MediaUploadSession> sessions) =>
        dbContext.MediaUploadSessions.RemoveRange(sessions);

    public Task<MediaUploadSession?> GetActiveByChecksumAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Guid uploadRevisionId,
        string checksum,
        CancellationToken cancellationToken = default)
    {
        var normalized = checksum.Trim().ToLowerInvariant();
        return dbContext.MediaUploadSessions.SingleOrDefaultAsync(
            session => session.TenantId == tenantId &&
                       session.FarmId == farmId &&
                       session.MissionId == missionId &&
                       session.UploadRevisionId == uploadRevisionId &&
                       session.ExpectedChecksum == normalized &&
                       (session.Status == MediaUploadSessionStatus.Pending ||
                        session.Status == MediaUploadSessionStatus.Verifying ||
                        session.Status == MediaUploadSessionStatus.Completed),
            cancellationToken);
    }
}
