using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Repositories;

internal sealed class MissionMediaRepository(
    MissionsDbContext dbContext)
    : IMissionMediaRepository
{
    public Task<List<MissionMedia>> ListTrackedLinksAsync(
        Guid missionId, IReadOnlyCollection<Guid>? mediaIds, CancellationToken cancellationToken)
    {
        var links = dbContext.MissionMedia
            .Include(link => link.Media)
            .Where(link => link.MissionId == missionId);

        if (mediaIds is not null)
        {
            links = links.Where(link => mediaIds.Contains(link.MediaId));
        }

        return links.ToListAsync(cancellationToken);
    }

    public void Add(
        MediaAsset mediaAsset,
        MissionMedia missionMedia)
    {
        ArgumentNullException.ThrowIfNull(mediaAsset);
        ArgumentNullException.ThrowIfNull(missionMedia);

        dbContext.MediaAssets.Add(mediaAsset);
        dbContext.MissionMedia.Add(missionMedia);
    }

    public void RemoveLinks(IReadOnlyCollection<MissionMedia> links) =>
        dbContext.MissionMedia.RemoveRange(links);

    public void RemoveAssets(IReadOnlyCollection<MediaAsset> assets) =>
        dbContext.MediaAssets.RemoveRange(assets);
}
