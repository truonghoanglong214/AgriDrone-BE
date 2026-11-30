namespace AgriDrone.Modules.Missions.Application.Features.Media.DeleteMissionMedia;

public sealed record DeleteMissionMediaResult(
    Guid MissionId,
    int DeletedCount,
    uint MissionVersion);
