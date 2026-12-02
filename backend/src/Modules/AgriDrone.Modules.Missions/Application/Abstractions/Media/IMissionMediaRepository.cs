using AgriDrone.Modules.Missions.Domain.Media;

namespace AgriDrone.Modules.Missions.Application.Abstractions.Media;

internal interface IMissionMediaRepository
{
    Task<List<MissionMedia>> ListTrackedLinksAsync(
        Guid missionId, IReadOnlyCollection<Guid>? mediaIds, CancellationToken cancellationToken);

    void Add(
        MediaAsset mediaAsset,
        MissionMedia missionMedia);

    void RemoveLinks(IReadOnlyCollection<MissionMedia> links);

    void RemoveAssets(IReadOnlyCollection<MediaAsset> assets);
}
