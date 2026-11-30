using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Services;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.CompareFarmBaseMaps;

internal sealed class CompareFarmBaseMapsQueryHandler(
    FarmsDbContext dbContext,
    FarmBaseMapReadAccess readAccess,
    IFarmBaseMapPreviewReader previewReader)
    : IRequestHandler<CompareFarmBaseMapsQuery, Result<CompareFarmBaseMapsResponse>>
{
    private sealed record PoleRow(
        Guid CandidateId,
        Guid? TargetPlantId,
        Guid? PlantProfileId,
        Guid? TargetPlantProfileId,
        string? PlantCode,
        int? RowIndex,
        int? ColumnIndex,
        double Lat,
        double Lon,
        double? PrevLat,
        double? PrevLon,
        string ReviewDecision);

    private sealed record ReplaceLinkRow(
        Guid OldProfileId,
        Guid NewProfileId);

    private sealed record ChangeEventRow(
        Guid Id,
        Guid? PlantId,
        string ChangeType,
        double? OldLat,
        double? OldLon,
        double? NewLat,
        double? NewLon,
        int? OldRow,
        int? NewRow,
        int? OldCol,
        int? NewCol,
        string? Notes,
        DateTimeOffset CreatedAt);

    public async Task<Result<CompareFarmBaseMapsResponse>> Handle(
        CompareFarmBaseMapsQuery request,
        CancellationToken cancellationToken)
    {
        var farm = await dbContext.Farms.AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == request.FarmId, cancellationToken);
        if (farm is null)
        {
            return Result.Failure<CompareFarmBaseMapsResponse>(
                AppError.NotFound("Farm.NotFound", $"Farm with ID {request.FarmId} was not found."));
        }

        var access = await readAccess.CheckAsync(farm.TenantId, farm.Id, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<CompareFarmBaseMapsResponse>(
                AppError.NotFound("Farm.NotFound", "Farm was not found."));
        }

        var visibleVersions = FarmBaseMapReadAccess.FilterUnpublishedMaps(
            dbContext.FarmBaseMapVersions.AsNoTracking().Where(v => v.FarmId == request.FarmId),
            access.OtherManagerOrderIds);
        var allVersions = await visibleVersions
            .Where(v => v.Status != FarmBaseMapStatus.Draft)
            .OrderBy(v => v.VersionNumber)
            .ToListAsync(cancellationToken);

        if (!access.CanReadDraft)
        {
            var readable = new List<FarmBaseMapVersion>(allVersions.Count);
            foreach (var version in allVersions)
            {
                if (await previewReader.CanOwnerReadAsync(
                        version.TenantId, version.FarmId, version.SourceSurveyOrderId, version.Id, cancellationToken))
                {
                    readable.Add(version);
                }
            }

            allVersions = readable;
        }

        if (allVersions.Count < 2 && (request.FromVersionId == null || request.ToVersionId == null))
        {
            return Result.Failure<CompareFarmBaseMapsResponse>(
                AppError.Validation("CompareBaseMaps.InsufficientVersions", "At least 2 published base map versions are required to perform a comparison."));
        }

        FarmBaseMapVersion? fromVersion;
        FarmBaseMapVersion? toVersion;

        if (request.FromVersionId.HasValue && request.ToVersionId.HasValue)
        {
            fromVersion = allVersions.FirstOrDefault(v => v.Id == request.FromVersionId.Value);
            toVersion = allVersions.FirstOrDefault(v => v.Id == request.ToVersionId.Value);
            if (access.CanReadDraft)
            {
                fromVersion ??= await visibleVersions
                    .FirstOrDefaultAsync(v => v.Id == request.FromVersionId.Value, cancellationToken);
                toVersion ??= await visibleVersions
                    .FirstOrDefaultAsync(v => v.Id == request.ToVersionId.Value, cancellationToken);
            }
            else if (fromVersion is null || toVersion is null)
            {
                var requestedExist = await dbContext.FarmBaseMapVersions.AsNoTracking()
                    .AnyAsync(v => v.FarmId == request.FarmId &&
                                   v.Status != FarmBaseMapStatus.Draft &&
                                   (v.Id == request.FromVersionId.Value || v.Id == request.ToVersionId.Value),
                        cancellationToken);
                if (requestedExist)
                {
                    return Result.Failure<CompareFarmBaseMapsResponse>(AppError.Conflict(
                        "FarmBaseMapVersion.PaymentRequired",
                        "Reviewed survey results remain locked until final settlement."));
                }
            }
        }
        else if (request.FromVersionNumber.HasValue && request.ToVersionNumber.HasValue)
        {
            fromVersion = allVersions.FirstOrDefault(v => v.VersionNumber == request.FromVersionNumber.Value);
            toVersion = allVersions.FirstOrDefault(v => v.VersionNumber == request.ToVersionNumber.Value);
            if (!access.CanReadDraft && (fromVersion is null || toVersion is null))
            {
                var requestedExist = await dbContext.FarmBaseMapVersions.AsNoTracking()
                    .AnyAsync(v => v.FarmId == request.FarmId &&
                                   v.Status != FarmBaseMapStatus.Draft &&
                                   (v.VersionNumber == request.FromVersionNumber.Value ||
                                    v.VersionNumber == request.ToVersionNumber.Value),
                        cancellationToken);
                if (requestedExist)
                {
                    return Result.Failure<CompareFarmBaseMapsResponse>(AppError.Conflict(
                        "FarmBaseMapVersion.PaymentRequired",
                        "Reviewed survey results remain locked until final settlement."));
                }
            }
        }
        else
        {
            // Default: 2 phiên bản mới nhất
            toVersion = allVersions[^1];
            fromVersion = allVersions[^2];
        }

        if (fromVersion is null)
        {
            return Result.Failure<CompareFarmBaseMapsResponse>(
                AppError.NotFound("CompareBaseMaps.FromVersionNotFound", "From base map version not found."));
        }

        if (toVersion is null)
        {
            return Result.Failure<CompareFarmBaseMapsResponse>(
                AppError.NotFound("CompareBaseMaps.ToVersionNotFound", "To base map version not found."));
        }

        // Hoán đổi nếu truyền ngược thứ tự
        if (fromVersion.VersionNumber > toVersion.VersionNumber)
        {
            (fromVersion, toVersion) = (toVersion, fromVersion);
        }

        var (fromIsV3, fromPoles) = await LoadVersionPolesAsync(request.FarmId, fromVersion, cancellationToken);
        var (toIsV3, toPoles) = await LoadVersionPolesAsync(request.FarmId, toVersion, cancellationToken);

        var activePolesByVersion = await FarmBaseMapPlantQueries.GetActivePoleCountsByVersionAsync(
            dbContext, request.FarmId, cancellationToken);

        var polesBefore = fromIsV3 ? fromPoles.Count : (activePolesByVersion.GetValueOrDefault(fromVersion.Id, 0) is > 0 and var fc ? fc : fromPoles.Count);
        var polesAfter = toIsV3 ? toPoles.Count : (activePolesByVersion.GetValueOrDefault(toVersion.Id, 0) is > 0 and var tc ? tc : toPoles.Count);

        var fromDate = fromVersion.PublishedAt ?? fromVersion.CreatedAt;
        var toDate = (toVersion.PublishedAt ?? toVersion.CreatedAt).AddSeconds(5);

        // Chỉ lấy change events phát sinh sau fromVersion đến hết toVersion (không kéo biến động của chính fromVersion).
        var intermediateVersionIds = await dbContext.FarmBaseMapVersions.AsNoTracking()
            .Where(v => v.FarmId == request.FarmId &&
                        v.Status != FarmBaseMapStatus.Draft &&
                        v.VersionNumber > fromVersion.VersionNumber &&
                        v.VersionNumber <= toVersion.VersionNumber)
            .Select(v => v.Id)
            .ToArrayAsync(cancellationToken);

        var changeEvents = await dbContext.Database.SqlQueryRaw<ChangeEventRow>(
            @"SELECT id AS ""Id"", plant_id AS ""PlantId"", change_type::text AS ""ChangeType"",
                     ST_Y(old_location::geometry) AS ""OldLat"", ST_X(old_location::geometry) AS ""OldLon"",
                     ST_Y(new_location::geometry) AS ""NewLat"", ST_X(new_location::geometry) AS ""NewLon"",
                     old_row_index AS ""OldRow"", new_row_index AS ""NewRow"",
                     old_column_index AS ""OldCol"", new_column_index AS ""NewCol"",
                     notes AS ""Notes"", created_at AS ""CreatedAt""
              FROM plant.plant_change_events
              WHERE farm_id = {0}
                AND ((farm_base_map_version_id IS NOT NULL AND farm_base_map_version_id = ANY({1}))
                     OR (farm_base_map_version_id IS NULL AND created_at > {2} AND created_at <= {3}))
                AND ({4} = false OR source::text = 'MANUAL')
              ORDER BY created_at ASC",
            request.FarmId, intermediateVersionIds, fromDate, toDate, fromIsV3 && toIsV3)
            .ToListAsync(cancellationToken);

        var changes = new List<ComparePoleChangeItemDto>();
        var createdCount = 0;
        var relocatedCount = 0;
        var replacedCount = 0;
        var unchangedCount = 0;

        if (fromIsV3 && toIsV3)
        {
            var fromByProfile = fromPoles
                .Where(p => p.PlantProfileId.HasValue)
                .GroupBy(p => p.PlantProfileId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            if (toVersion.PredecessorVersionId == fromVersion.Id)
            {
                var retainedOrReplacedFromProfiles = new HashSet<Guid>();

                foreach (var c in toPoles)
                {
                    var row = c.RowIndex ?? 0;
                    var col = c.ColumnIndex ?? 0;
                    var newPos = new GeoCoordinateDto(c.Lat, c.Lon);
                    var code = FormatPlantCode(request.FarmId, c.PlantCode, row, col);
                    var plantId = c.TargetPlantId ?? c.PlantProfileId ?? c.CandidateId;

                    switch (c.ReviewDecision)
                    {
                        case "CreateNew":
                            createdCount++;
                            changes.Add(new ComparePoleChangeItemDto(
                                PlantId: plantId,
                                PlantCode: code,
                                ChangeType: "CREATED",
                                Row: row,
                                Col: col,
                                NewPosition: newPos,
                                OldPosition: null,
                                DistanceMovedM: null,
                                Notes: "Trụ cây mới được trồng thêm trong đợt bay này"));
                            break;

                        case "Relocate":
                            relocatedCount++;
                            if (c.PlantProfileId.HasValue)
                                retainedOrReplacedFromProfiles.Add(c.PlantProfileId.Value);
                            if (c.TargetPlantProfileId.HasValue)
                                retainedOrReplacedFromProfiles.Add(c.TargetPlantProfileId.Value);

                            var oldRelocatePole = (c.TargetPlantProfileId ?? c.PlantProfileId) is Guid rProf &&
                                fromByProfile.TryGetValue(rProf, out var rMatch) ? rMatch : null;
                            var oldRelocatePos = ResolveOldPosition(c, oldRelocatePole);
                            var distMoved = oldRelocatePos is null
                                ? (double?)null
                                : Math.Round(CalculateDistanceM(oldRelocatePos.Lat, oldRelocatePos.Lon, c.Lat, c.Lon), 2);

                            changes.Add(new ComparePoleChangeItemDto(
                                PlantId: plantId,
                                PlantCode: code,
                                ChangeType: "RELOCATED",
                                Row: row,
                                Col: col,
                                NewPosition: newPos,
                                OldPosition: oldRelocatePos,
                                DistanceMovedM: distMoved,
                                Notes: distMoved.HasValue ? $"Nắn chỉnh vị trí dịch chuyển {distMoved.Value}m" : "Nắn chỉnh vị trí trụ"));
                            break;

                        case "Replace":
                            replacedCount++;
                            if (c.TargetPlantProfileId.HasValue)
                                retainedOrReplacedFromProfiles.Add(c.TargetPlantProfileId.Value);

                            var oldReplacePole = c.TargetPlantProfileId is Guid repProf &&
                                fromByProfile.TryGetValue(repProf, out var repMatch) ? repMatch : null;
                            var oldReplacePos = ResolveOldPosition(c, oldReplacePole);
                            var repDist = oldReplacePos is null
                                ? (double?)null
                                : Math.Round(CalculateDistanceM(oldReplacePos.Lat, oldReplacePos.Lon, c.Lat, c.Lon), 2);

                            changes.Add(new ComparePoleChangeItemDto(
                                PlantId: plantId,
                                PlantCode: code,
                                ChangeType: "REPLACED",
                                Row: row,
                                Col: col,
                                NewPosition: newPos,
                                OldPosition: oldReplacePos,
                                DistanceMovedM: repDist,
                                Notes: "Trụ cũ bị hư hỏng/chết được thay thế bằng trụ mới"));
                            break;

                        default:
                            unchangedCount++;
                            if (c.PlantProfileId.HasValue)
                                retainedOrReplacedFromProfiles.Add(c.PlantProfileId.Value);
                            if (c.TargetPlantProfileId.HasValue)
                                retainedOrReplacedFromProfiles.Add(c.TargetPlantProfileId.Value);
                            break;
                    }
                }

                foreach (var oldPole in fromPoles)
                {
                    if (oldPole.PlantProfileId is Guid oldProf && retainedOrReplacedFromProfiles.Contains(oldProf))
                        continue;

                    var row = oldPole.RowIndex ?? 0;
                    var col = oldPole.ColumnIndex ?? 0;
                    changes.Add(new ComparePoleChangeItemDto(
                        PlantId: oldPole.TargetPlantId ?? oldPole.PlantProfileId ?? oldPole.CandidateId,
                        PlantCode: FormatPlantCode(request.FarmId, oldPole.PlantCode, row, col),
                        ChangeType: "REMOVED",
                        Row: row,
                        Col: col,
                        NewPosition: null,
                        OldPosition: new GeoCoordinateDto(oldPole.Lat, oldPole.Lon),
                        DistanceMovedM: null,
                        Notes: "Trụ cây không còn tồn tại ở đợt bay sau"));
                }
            }
            else
            {
                var replaceLinks = await dbContext.Database.SqlQueryRaw<ReplaceLinkRow>(
                    @"SELECT i.target_plant_profile_id AS ""OldProfileId"",
                             i.plant_profile_id AS ""NewProfileId""
                      FROM survey.survey_order_pole_count_snapshots s
                      JOIN farm.farm_base_map_versions m
                        ON m.id = s.farm_base_map_version_id
                       AND m.source_survey_order_id = s.survey_order_id
                      JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
                      WHERE s.farm_id = {0}
                        AND m.version_number > {1}
                        AND m.version_number <= {2}
                        AND i.is_accepted
                        AND i.is_strictly_in_boundary
                        AND i.review_decision = 'Replace'
                        AND i.target_plant_profile_id IS NOT NULL
                        AND i.plant_profile_id IS NOT NULL
                      ORDER BY m.version_number ASC, i.id ASC",
                    request.FarmId, fromVersion.VersionNumber, toVersion.VersionNumber)
                    .ToListAsync(cancellationToken);

                var nextByOld = replaceLinks
                    .GroupBy(l => l.OldProfileId)
                    .ToDictionary(g => g.Key, g => g.First().NewProfileId);

                var originByFinalProfile = new Dictionary<Guid, PoleRow>();
                var accountReplacedOrigins = new HashSet<Guid>();
                foreach (var oldPole in fromPoles)
                {
                    if (oldPole.PlantProfileId is not Guid startProfile)
                        continue;

                    var cursor = startProfile;
                    var visited = new HashSet<Guid> { cursor };
                    while (nextByOld.TryGetValue(cursor, out var nextProfile) && visited.Add(nextProfile))
                    {
                        cursor = nextProfile;
                    }

                    if (cursor != startProfile)
                    {
                        originByFinalProfile.TryAdd(cursor, oldPole);
                    }
                }

                var toProfileSet = toPoles
                    .Where(p => p.PlantProfileId.HasValue)
                    .Select(p => p.PlantProfileId!.Value)
                    .ToHashSet();

                foreach (var c in toPoles)
                {
                    var row = c.RowIndex ?? 0;
                    var col = c.ColumnIndex ?? 0;
                    var newPos = new GeoCoordinateDto(c.Lat, c.Lon);
                    var code = FormatPlantCode(request.FarmId, c.PlantCode, row, col);
                    var plantId = c.TargetPlantId ?? c.PlantProfileId ?? c.CandidateId;

                    if (c.PlantProfileId is Guid profId && fromByProfile.TryGetValue(profId, out var oldPole))
                    {
                        var distMoved = Math.Round(CalculateDistanceM(oldPole.Lat, oldPole.Lon, c.Lat, c.Lon), 2);
                        if (distMoved >= 0.05 || oldPole.RowIndex != c.RowIndex || oldPole.ColumnIndex != c.ColumnIndex)
                        {
                            relocatedCount++;
                            changes.Add(new ComparePoleChangeItemDto(
                                PlantId: plantId,
                                PlantCode: code,
                                ChangeType: "RELOCATED",
                                Row: row,
                                Col: col,
                                NewPosition: newPos,
                                OldPosition: new GeoCoordinateDto(oldPole.Lat, oldPole.Lon),
                                DistanceMovedM: distMoved,
                                Notes: $"Nắn chỉnh vị trí dịch chuyển {distMoved}m"));
                        }
                        else
                        {
                            unchangedCount++;
                        }
                    }
                    else if (c.PlantProfileId is Guid repFinalId && originByFinalProfile.TryGetValue(repFinalId, out var repOrigin))
                    {
                        replacedCount++;
                        if (repOrigin.PlantProfileId.HasValue)
                            accountReplacedOrigins.Add(repOrigin.PlantProfileId.Value);

                        var distMoved = Math.Round(CalculateDistanceM(repOrigin.Lat, repOrigin.Lon, c.Lat, c.Lon), 2);
                        changes.Add(new ComparePoleChangeItemDto(
                            PlantId: plantId,
                            PlantCode: code,
                            ChangeType: "REPLACED",
                            Row: row,
                            Col: col,
                            NewPosition: newPos,
                            OldPosition: new GeoCoordinateDto(repOrigin.Lat, repOrigin.Lon),
                            DistanceMovedM: distMoved,
                            Notes: "Trụ cũ bị hư hỏng/chết được thay thế bằng trụ mới"));
                    }
                    else
                    {
                        createdCount++;
                        changes.Add(new ComparePoleChangeItemDto(
                            PlantId: plantId,
                            PlantCode: code,
                            ChangeType: "CREATED",
                            Row: row,
                            Col: col,
                            NewPosition: newPos,
                            OldPosition: null,
                            DistanceMovedM: null,
                            Notes: "Trụ cây mới được trồng thêm trong đợt bay này"));
                    }
                }

                foreach (var oldPole in fromPoles)
                {
                    if (oldPole.PlantProfileId is Guid oldProf &&
                        (toProfileSet.Contains(oldProf) || accountReplacedOrigins.Contains(oldProf)))
                    {
                        continue;
                    }

                    var row = oldPole.RowIndex ?? 0;
                    var col = oldPole.ColumnIndex ?? 0;
                    changes.Add(new ComparePoleChangeItemDto(
                        PlantId: oldPole.TargetPlantId ?? oldPole.PlantProfileId ?? oldPole.CandidateId,
                        PlantCode: FormatPlantCode(request.FarmId, oldPole.PlantCode, row, col),
                        ChangeType: "REMOVED",
                        Row: row,
                        Col: col,
                        NewPosition: null,
                        OldPosition: new GeoCoordinateDto(oldPole.Lat, oldPole.Lon),
                        DistanceMovedM: null,
                        Notes: "Trụ cây không còn tồn tại ở đợt bay sau"));
                }
            }
        }
        else
        {
            var fromByTargetPlant = fromPoles
                .Where(p => p.TargetPlantId.HasValue)
                .GroupBy(p => p.TargetPlantId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var c in toPoles)
            {
                var row = c.RowIndex ?? 0;
                var col = c.ColumnIndex ?? 0;
                var newPos = new GeoCoordinateDto(c.Lat, c.Lon);
                var code = FormatPlantCode(request.FarmId, c.PlantCode, row, col);

                switch (c.ReviewDecision)
                {
                    case "CreateNew":
                        createdCount++;
                        changes.Add(new ComparePoleChangeItemDto(
                            PlantId: c.TargetPlantId ?? c.CandidateId,
                            PlantCode: code,
                            ChangeType: "CREATED",
                            Row: row,
                            Col: col,
                            NewPosition: newPos,
                            OldPosition: null,
                            DistanceMovedM: null,
                            Notes: "Trụ cây mới được trồng thêm trong đợt bay này"));
                        break;

                    case "Relocate":
                        relocatedCount++;
                        var evt = changeEvents.FirstOrDefault(e =>
                            (e.PlantId == c.TargetPlantId || (e.NewRow == row && e.NewCol == col)) && e.OldLat.HasValue);
                        GeoCoordinateDto? oldPos = null;
                        double? distM = null;

                        if (evt?.OldLat != null && evt?.OldLon != null)
                        {
                            oldPos = new GeoCoordinateDto(evt.OldLat.Value, evt.OldLon.Value);
                        }
                        else if (c.TargetPlantId is Guid tpId && fromByTargetPlant.TryGetValue(tpId, out var fromLegacy))
                        {
                            oldPos = new GeoCoordinateDto(fromLegacy.Lat, fromLegacy.Lon);
                        }

                        if (oldPos is not null)
                        {
                            distM = Math.Round(CalculateDistanceM(oldPos.Lat, oldPos.Lon, c.Lat, c.Lon), 2);
                        }

                        changes.Add(new ComparePoleChangeItemDto(
                            PlantId: c.TargetPlantId ?? c.CandidateId,
                            PlantCode: code,
                            ChangeType: "RELOCATED",
                            Row: row,
                            Col: col,
                            NewPosition: newPos,
                            OldPosition: oldPos,
                            DistanceMovedM: distM,
                            Notes: distM.HasValue ? $"Nắn chỉnh vị trí dịch chuyển {distM.Value}m" : "Nắn chỉnh vị trí trụ"));
                        break;

                    case "Replace":
                        replacedCount++;
                        changes.Add(new ComparePoleChangeItemDto(
                            PlantId: c.TargetPlantId ?? c.CandidateId,
                            PlantCode: code,
                            ChangeType: "REPLACED",
                            Row: row,
                            Col: col,
                            NewPosition: newPos,
                            OldPosition: null,
                            DistanceMovedM: null,
                            Notes: "Trụ cũ bị hư hỏng/chết được thay thế bằng trụ mới"));
                        break;

                    default: // MatchExisting
                        unchangedCount++;
                        break;
                }
            }
        }

        // Bổ sung các biến động thủ công từ bảng phụ nếu chưa nằm trong changes
        foreach (var e in changeEvents)
        {
            var isRemoved = string.Equals(e.ChangeType, "RemovedPlant", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(e.ChangeType, "REMOVED_PLANT", StringComparison.OrdinalIgnoreCase);

            var isNew = string.Equals(e.ChangeType, "NewPlant", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(e.ChangeType, "NEW_PLANT", StringComparison.OrdinalIgnoreCase);

            var isRelocated = string.Equals(e.ChangeType, "MappingDifference", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(e.ChangeType, "MAPPING_DIFFERENCE", StringComparison.OrdinalIgnoreCase);

            if (isRemoved)
            {
                var row = e.OldRow ?? e.NewRow ?? 0;
                var col = e.OldCol ?? e.NewCol ?? 0;
                if (!changes.Any(c => c.ChangeType == "REMOVED" && c.Row == row && c.Col == col))
                {
                    changes.Add(new ComparePoleChangeItemDto(
                        PlantId: e.PlantId,
                        PlantCode: $"P-{request.FarmId.ToString()[..4]}-{row:D3}-{col:D3}",
                        ChangeType: "REMOVED",
                        Row: row,
                        Col: col,
                        NewPosition: null,
                        OldPosition: (e.OldLat.HasValue && e.OldLon.HasValue) ? new GeoCoordinateDto(e.OldLat.Value, e.OldLon.Value) : null,
                        DistanceMovedM: null,
                        Notes: e.Notes ?? "Trụ cây đã bị nhổ bỏ hoặc đốn hạ khỏi thực địa"));
                }
            }
            else if (isNew)
            {
                var row = e.NewRow ?? 0;
                var col = e.NewCol ?? 0;
                if (!changes.Any(c => c.Row == row && c.Col == col))
                {
                    createdCount++;
                    changes.Add(new ComparePoleChangeItemDto(
                        PlantId: e.PlantId,
                        PlantCode: $"P-{request.FarmId.ToString()[..4]}-{row:D3}-{col:D3}",
                        ChangeType: "CREATED",
                        Row: row,
                        Col: col,
                        NewPosition: (e.NewLat.HasValue && e.NewLon.HasValue) ? new GeoCoordinateDto(e.NewLat.Value, e.NewLon.Value) : null,
                        OldPosition: null,
                        DistanceMovedM: null,
                        Notes: e.Notes ?? "Trụ cây mới được trồng thêm thủ công"));
                }
            }
            else if (isRelocated)
            {
                var row = e.NewRow ?? e.OldRow ?? 0;
                var col = e.NewCol ?? e.OldCol ?? 0;
                if (!changes.Any(c => c.ChangeType == "RELOCATED" && c.Row == row && c.Col == col))
                {
                    relocatedCount++;
                    double? distM = null;
                    if (e.OldLat.HasValue && e.OldLon.HasValue && e.NewLat.HasValue && e.NewLon.HasValue)
                    {
                        distM = Math.Round(CalculateDistanceM(e.OldLat.Value, e.OldLon.Value, e.NewLat.Value, e.NewLon.Value), 2);
                    }

                    changes.Add(new ComparePoleChangeItemDto(
                        PlantId: e.PlantId,
                        PlantCode: $"P-{request.FarmId.ToString()[..4]}-{row:D3}-{col:D3}",
                        ChangeType: "RELOCATED",
                        Row: row,
                        Col: col,
                        NewPosition: (e.NewLat.HasValue && e.NewLon.HasValue) ? new GeoCoordinateDto(e.NewLat.Value, e.NewLon.Value) : null,
                        OldPosition: (e.OldLat.HasValue && e.OldLon.HasValue) ? new GeoCoordinateDto(e.OldLat.Value, e.OldLon.Value) : null,
                        DistanceMovedM: distM,
                        Notes: e.Notes ?? (distM.HasValue ? $"Nắn chỉnh vị trí dịch chuyển {distM.Value}m" : "Nắn chỉnh vị trí trụ")));
                }
            }
        }

        var removedCount = changes.Count(c => c.ChangeType == "REMOVED");

        var summary = new CompareSummaryDto(
            PolesBefore: polesBefore,
            PolesAfter: polesAfter,
            NetChange: polesAfter - polesBefore,
            CreatedCount: createdCount,
            RemovedCount: removedCount,
            RelocatedCount: relocatedCount,
            ReplacedCount: replacedCount,
            UnchangedCount: unchangedCount);

        var fromBaseline = fromVersion.BaselineMapVersionId ?? fromVersion.Id;
        var toBaseline = toVersion.BaselineMapVersionId ?? toVersion.Id;
        var isCompatible = fromBaseline == toBaseline;
        var compatibilityReason = isCompatible
            ? "COMPATIBLE"
            : "BASELINE_MISMATCH: The compared base map versions belong to different baseline genealogies.";

        var response = new CompareFarmBaseMapsResponse(
            FarmId: request.FarmId,
            FromVersionNumber: fromVersion.VersionNumber,
            FromVersionId: fromVersion.Id,
            FromVersionDate: fromVersion.PublishedAt ?? fromVersion.CreatedAt,
            ToVersionNumber: toVersion.VersionNumber,
            ToVersionId: toVersion.Id,
            ToVersionDate: toVersion.PublishedAt ?? toVersion.CreatedAt,
            Summary: summary,
            Changes: changes,
            IsCompatible: isCompatible,
            CompatibilityReason: compatibilityReason);

        return Result.Success(response);
    }

    private async Task<(bool IsV3Snapshot, List<PoleRow> Poles)> LoadVersionPolesAsync(
        Guid farmId,
        FarmBaseMapVersion version,
        CancellationToken cancellationToken)
    {
        var snapshotRows = await dbContext.Database.SqlQueryRaw<PoleRow>(
            @"SELECT mc.candidate_id AS ""CandidateId"",
                     COALESCE(p.id, i.target_plant_id) AS ""TargetPlantId"",
                     i.plant_profile_id AS ""PlantProfileId"",
                     i.target_plant_profile_id AS ""TargetPlantProfileId"",
                     COALESCE(p.plant_code, mc.tree_id) AS ""PlantCode"",
                     i.effective_row_index AS ""RowIndex"",
                     i.effective_column_index AS ""ColumnIndex"",
                     ST_Y(i.effective_position::geometry) AS ""Lat"",
                     ST_X(i.effective_position::geometry) AS ""Lon"",
                     ST_Y(i.previous_position::geometry) AS ""PrevLat"",
                     ST_X(i.previous_position::geometry) AS ""PrevLon"",
                     i.review_decision AS ""ReviewDecision""
              FROM survey.survey_order_pole_count_snapshots s
              JOIN survey.survey_order_pole_count_snapshot_items i ON i.snapshot_id = s.id
              LEFT JOIN farm.mapping_candidates mc ON mc.id = i.mapping_candidate_id
              LEFT JOIN plant.plants p ON p.farm_id = i.farm_id AND p.plant_profile_id = i.plant_profile_id
              WHERE s.farm_id = {0}
                AND s.farm_base_map_version_id = {1}
                AND s.survey_order_id = {2}
                AND i.is_accepted
                AND i.is_strictly_in_boundary
              ORDER BY i.effective_row_index, i.effective_column_index, i.id",
            farmId, version.Id, version.SourceSurveyOrderId)
            .ToListAsync(cancellationToken);

        if (snapshotRows.Count > 0)
        {
            return (true, snapshotRows);
        }

        var hasV3Snapshot = await dbContext.Database.SqlQueryRaw<bool>(
            @"SELECT EXISTS (
                  SELECT 1
                  FROM survey.survey_order_pole_count_snapshots s
                  WHERE s.farm_id = {0}
                    AND s.farm_base_map_version_id = {1}
                    AND s.survey_order_id = {2}
              ) AS ""Value""",
            farmId, version.Id, version.SourceSurveyOrderId)
            .FirstOrDefaultAsync(cancellationToken);

        if (hasV3Snapshot)
        {
            return (true, snapshotRows);
        }

        var candidateRows = await dbContext.Database.SqlQueryRaw<PoleRow>(
            @"SELECT c.candidate_id AS ""CandidateId"",
                     COALESCE(c.corrected_matched_plant_id, c.proposed_matched_plant_id) AS ""TargetPlantId"",
                     NULL::uuid AS ""PlantProfileId"",
                     NULL::uuid AS ""TargetPlantProfileId"",
                     c.tree_id AS ""PlantCode"",
                     COALESCE(c.corrected_row_index, c.proposed_row_index) AS ""RowIndex"",
                     COALESCE(c.corrected_column_index, c.proposed_column_index) AS ""ColumnIndex"",
                     ST_Y(COALESCE(c.corrected_position, c.original_position)::geometry) AS ""Lat"",
                     ST_X(COALESCE(c.corrected_position, c.original_position)::geometry) AS ""Lon"",
                     NULL::double precision AS ""PrevLat"",
                     NULL::double precision AS ""PrevLon"",
                     c.review_decision::text AS ""ReviewDecision""
              FROM farm.mapping_candidates c
              JOIN farm.mapping_candidate_batches b ON b.id = c.batch_id
              WHERE b.farm_base_map_version_id = {0}
                AND c.review_decision IN ('CreateNew', 'MatchExisting', 'Relocate', 'Replace')",
            version.Id)
            .ToListAsync(cancellationToken);

        return (false, candidateRows);
    }

    private static string FormatPlantCode(Guid farmId, string? plantCode, int row, int col) =>
        !string.IsNullOrWhiteSpace(plantCode)
            ? plantCode
            : $"P-{farmId.ToString()[..4]}-{row:D3}-{col:D3}";

    private static GeoCoordinateDto? ResolveOldPosition(PoleRow current, PoleRow? previous)
    {
        if (current.PrevLat.HasValue && current.PrevLon.HasValue)
        {
            return new GeoCoordinateDto(current.PrevLat.Value, current.PrevLon.Value);
        }

        return previous is null
            ? null
            : new GeoCoordinateDto(previous.Lat, previous.Lon);
    }

    private static double CalculateDistanceM(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371000;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}

