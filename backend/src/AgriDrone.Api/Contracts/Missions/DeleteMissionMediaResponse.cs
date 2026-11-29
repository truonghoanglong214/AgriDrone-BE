namespace AgriDrone.Api.Contracts.Missions;

public sealed record DeleteMissionMediaResponse(
    Guid MissionId,
    int DeletedCount,
    uint MissionVersion);
