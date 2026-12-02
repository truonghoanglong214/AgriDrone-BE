using AgriDrone.Modules.Missions.Application.Abstractions.Missions;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class MissionImageJobTransaction(MissionsDbContext dbContext) : IMissionImageJobTransaction
{
    public async Task<Result<T>> ExecuteInMissionLockAsync<T>(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var locked = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM mission.drone_missions
            WHERE id = {missionId} AND tenant_id = {tenantId} AND farm_id = {farmId}
            FOR UPDATE
            """).ToListAsync(cancellationToken);

        if (locked.Count == 0)
        {
            return Result.Failure<T>(MissionError.NotFound(missionId));
        }

        var result = await action(cancellationToken);
        if (result.IsSuccess)
        {
            await tx.CommitAsync(cancellationToken);
        }

        return result;
    }

    public Task<ProcessedGeoTiffSource?> FindLatestProcessedGeoTiffAsync(
        Guid tenantId,
        Guid farmId,
        Guid missionId,
        string? requestedKey,
        CancellationToken cancellationToken) =>
        dbContext.MissionMedia
            .AsNoTracking()
            .Where(link => link.MissionId == missionId &&
                link.MediaRole == MissionMediaRole.ProcessedImage &&
                link.Media.TenantId == tenantId &&
                link.Media.FarmId == farmId &&
                link.Media.MimeType == "image/tiff" &&
                link.Media.StorageStatus == MediaStorageStatus.Active &&
                link.Media.DeletedAt == null &&
                (requestedKey == null || link.Media.StorageKey == requestedKey))
            .OrderByDescending(link => link.CreatedAt)
            .ThenByDescending(link => link.MediaId)
            .Select(link => new ProcessedGeoTiffSource(link.Media.StorageKey, link.Media.Checksum))
            .FirstOrDefaultAsync(cancellationToken);
}
