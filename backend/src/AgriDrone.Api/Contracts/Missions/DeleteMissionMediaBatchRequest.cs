namespace AgriDrone.Api.Contracts.Missions;

public sealed record DeleteMissionMediaBatchRequest(
    IReadOnlyList<Guid> MediaAssetIds);
