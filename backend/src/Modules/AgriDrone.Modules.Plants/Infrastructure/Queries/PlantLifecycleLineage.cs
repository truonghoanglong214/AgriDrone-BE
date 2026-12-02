using AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;

namespace AgriDrone.Modules.Plants.Infrastructure.Queries;

internal static class PlantLifecycleLineage
{
    internal sealed record PlantNodeRow(
        Guid Id,
        Guid FarmId,
        string PlantCode,
        int? RowIndex,
        int? ColumnIndex,
        double? Lat,
        double? Lon,
        string LifecycleStatus,
        Guid? CurrentMapVersionId,
        Guid? PlantProfileId,
        Guid? ReplacedPlantId,
        Guid? CreatedFromMissionId,
        DateTimeOffset? MappedAt,
        DateTimeOffset CreatedAt);

    internal sealed record ProfileNodeRow(
        Guid Id,
        Guid? PredecessorProfileId,
        Guid BaselineMapVersionId,
        Guid CurrentMapVersionId);

    internal sealed record MapVersionRow(
        Guid Id,
        int VersionNumber,
        string Status,
        Guid SourceSurveyOrderId,
        Guid? SourceMissionId,
        string? Scope,
        string? OrderStatus,
        DateTimeOffset? PublishedAt,
        DateTimeOffset CreatedAt);

    internal sealed record ReleasedV3MapRow(
        Guid MapId,
        Guid OrderId,
        Guid? SourceMissionId,
        Guid ApprovalId,
        DateTimeOffset PublishedAt,
        Guid[] MediaIds);

    internal sealed record ReleasedSnapshotStateRow(
        Guid MapVersionId,
        int? RowIndex,
        int? ColumnIndex,
        double Lat,
        double Lon,
        DateTimeOffset PublishedAt);

    internal sealed record ChangeEventRow(
        Guid Id,
        Guid? PlantId,
        string ChangeType,
        string Source,
        double? OldLat,
        double? OldLon,
        double? NewLat,
        double? NewLon,
        int? OldRow,
        int? NewRow,
        int? OldCol,
        int? NewCol,
        string? Notes,
        Guid? MissionId,
        string? MissionCode,
        Guid? CreatedBy,
        DateTimeOffset CreatedAt,
        Guid? FarmBaseMapVersionId,
        int? VersionNumber,
        Guid? SourceSurveyOrderId,
        string? OrderScope,
        Guid? MissionCaptureAttemptId,
        Guid? MissionOrderId);

    internal sealed record ProfileObservationRow(
        Guid Id,
        Guid PlantProfileId,
        Guid SurveyOrderId,
        Guid FarmBaseMapVersionId,
        int? VersionNumber,
        string? OrderScope,
        Guid? MissionId,
        string? MissionCode,
        double Lat,
        double Lon,
        double ObservedDistanceM,
        Guid ObservedBy,
        DateTimeOffset ObservedAt);

    internal sealed record EffectiveCurrentState(
        GeoPointDto? Location,
        int? RowIndex,
        int? ColumnIndex,
        string LifecycleStatus,
        Guid? MapVersionId,
        DateTimeOffset? MappedAt);

    internal static bool IsMapVisibleToOwner(
        Guid mapId,
        IReadOnlyDictionary<Guid, MapVersionRow> mapById,
        IReadOnlyDictionary<Guid, ReleasedV3MapRow> releasedByMapId)
    {
        if (releasedByMapId.ContainsKey(mapId))
            return true;

        return mapById.TryGetValue(mapId, out var map) &&
               string.Equals(map.Scope, "LEGACY", StringComparison.OrdinalIgnoreCase) &&
               !string.Equals(map.OrderStatus, "CANCELLED", StringComparison.OrdinalIgnoreCase) &&
               map.Status is "PUBLISHED" or "SUPERSEDED";
    }

    internal static bool IsMapVisibleToCaller(
        Guid? mapId,
        bool canReadInternal,
        IReadOnlyDictionary<Guid, MapVersionRow> mapById,
        IReadOnlyDictionary<Guid, ReleasedV3MapRow> releasedByMapId)
    {
        if (!mapId.HasValue)
            return true;

        if (canReadInternal)
            return !mapById.TryGetValue(mapId.Value, out var m) || m.Status != "DRAFT";

        return IsMapVisibleToOwner(mapId.Value, mapById, releasedByMapId);
    }

    internal static (List<PlantNodeRow> Plants, List<Guid> ProfileIds) BuildChain(
        PlantNodeRow rootPlant,
        IReadOnlyList<PlantNodeRow> farmPlants,
        IReadOnlyDictionary<Guid, PlantNodeRow> plantById,
        IReadOnlyList<ProfileNodeRow> farmProfiles,
        IReadOnlyDictionary<Guid, ProfileNodeRow> profileById,
        bool canReadInternal,
        IReadOnlyDictionary<Guid, MapVersionRow> mapById,
        IReadOnlyDictionary<Guid, ReleasedV3MapRow> releasedByMapId)
    {
        var successorsByPlant = farmPlants
            .Where(p => p.ReplacedPlantId.HasValue)
            .GroupBy(p => p.ReplacedPlantId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var plantsByProfile = farmPlants
            .Where(p => p.PlantProfileId.HasValue)
            .GroupBy(p => p.PlantProfileId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var successorsByProfile = farmProfiles
            .Where(p => p.PredecessorProfileId.HasValue)
            .GroupBy(p => p.PredecessorProfileId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var visitedPlantIds = new HashSet<Guid> { rootPlant.Id };
        var visitedProfileIds = new HashSet<Guid>();
        var queue = new Queue<Guid>();
        queue.Enqueue(rootPlant.Id);

        if (rootPlant.PlantProfileId is Guid rootProfileId)
            visitedProfileIds.Add(rootProfileId);

        while (queue.Count > 0)
        {
            var currentPlantId = queue.Dequeue();
            if (!plantById.TryGetValue(currentPlantId, out var current))
                continue;

            if (current.ReplacedPlantId is Guid prevPlantId &&
                plantById.TryGetValue(prevPlantId, out var prevPlant) &&
                IsMapVisibleToCaller(prevPlant.CurrentMapVersionId, canReadInternal, mapById, releasedByMapId) &&
                visitedPlantIds.Add(prevPlantId))
            {
                queue.Enqueue(prevPlantId);
                if (prevPlant.PlantProfileId is Guid ppId)
                    visitedProfileIds.Add(ppId);
            }

            if (successorsByPlant.TryGetValue(currentPlantId, out var nextPlants))
            {
                foreach (var next in nextPlants)
                {
                    if (IsMapVisibleToCaller(next.CurrentMapVersionId, canReadInternal, mapById, releasedByMapId) &&
                        visitedPlantIds.Add(next.Id))
                    {
                        queue.Enqueue(next.Id);
                        if (next.PlantProfileId is Guid npId)
                            visitedProfileIds.Add(npId);
                    }
                }
            }
        }

        // Walk PlantProfile predecessor/successor links in case profile lineage bridges across plants.
        var profileQueue = new Queue<Guid>(visitedProfileIds);
        while (profileQueue.Count > 0)
        {
            var curProfId = profileQueue.Dequeue();
            if (profileById.TryGetValue(curProfId, out var prof) &&
                prof.PredecessorProfileId is Guid prevProfId &&
                (!profileById.TryGetValue(prevProfId, out var prevProf) ||
                 IsMapVisibleToCaller(prevProf.BaselineMapVersionId, canReadInternal, mapById, releasedByMapId)) &&
                visitedProfileIds.Add(prevProfId))
            {
                profileQueue.Enqueue(prevProfId);
            }

            if (successorsByProfile.TryGetValue(curProfId, out var nextProfs))
            {
                foreach (var nextProf in nextProfs)
                {
                    if (IsMapVisibleToCaller(nextProf.BaselineMapVersionId, canReadInternal, mapById, releasedByMapId) &&
                        visitedProfileIds.Add(nextProf.Id))
                    {
                        profileQueue.Enqueue(nextProf.Id);
                    }
                }
            }

            if (plantsByProfile.TryGetValue(curProfId, out var linkedPlants))
            {
                foreach (var lp in linkedPlants)
                {
                    if (IsMapVisibleToCaller(lp.CurrentMapVersionId, canReadInternal, mapById, releasedByMapId))
                        visitedPlantIds.Add(lp.Id);
                }
            }
        }

        var orderedPlants = visitedPlantIds
            .Select(id => plantById[id])
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToList();

        return (orderedPlants, visitedProfileIds.ToList());
    }
}
