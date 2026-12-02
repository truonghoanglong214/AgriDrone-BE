using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;
using NetTopologySuite.IO;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-30a: Gop nhieu vung benh PROPOSED thanh mot vung moi.
/// Tạo vùng mới từ geometry được gửi lên và đánh dấu các vùng nguồn là REJECTED.
/// </summary>
internal sealed class MergeDiseaseZonesCommandHandler(
    ILegacyPlantHealthZoneStore zoneStore,
    ISystemManagerAccessService managerAccessService,
    ILogger<MergeDiseaseZonesCommandHandler> logger)
    : IRequestHandler<MergeDiseaseZonesCommand, Result<MergeDiseaseZonesResult>>
{
    public async Task<Result<MergeDiseaseZonesResult>> Handle(
        MergeDiseaseZonesCommand request,
        CancellationToken cancellationToken)
    {
        // 1. Auth
        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<MergeDiseaseZonesResult>(
                AppError.Forbidden("MergeZones.FarmAccessDenied", "Access denied."));
        }

        if (request.ZoneIds.Count < 2)
        {
            return Result.Failure<MergeDiseaseZonesResult>(
                AppError.Validation("MergeZones.MinimumZones", "At least 2 zones required to merge."));
        }

        // 2. Load source zones - phai thuoc farm va trang thai PROPOSED
        var zoneIdArray = request.ZoneIds.ToArray();
        var zones = new List<MergeZoneData>();
        foreach (var zid in zoneIdArray)
        {
            var zone = await zoneStore.FindMergeSourceAsync(zid, request.FarmId, cancellationToken);

            if (zone is null)
            {
                return Result.Failure<MergeDiseaseZonesResult>(
                    AppError.NotFound("MergeZones.ZoneNotFound",
                        $"Zone {zid} not found for this farm."));
            }

            if (zone.Status != "PROPOSED")
            {
                return Result.Failure<MergeDiseaseZonesResult>(
                    AppError.Conflict("MergeZones.InvalidStatus",
                        $"Zone {zid} is not PROPOSED (status={zone.Status}). Only PROPOSED zones can be merged."));
            }

            zones.Add(zone);
        }

        // 3. Lay tat ca plant members tu source zones (deduplicate)
        var allMembers = new Dictionary<Guid, double>();
        foreach (var zid in zoneIdArray)
        {
            var members = await zoneStore.ListMergeMembersAsync(zid, cancellationToken);

            foreach (var m in members)
            {
                if (!allMembers.TryGetValue(m.PlantId, out var existingConfidence) || existingConfidence < m.Confidence)
                {
                    allMembers[m.PlantId] = m.Confidence;
                }
            }
        }

        if (allMembers.Count == 0)
        {
            return Result.Failure<MergeDiseaseZonesResult>(
                AppError.Validation("MergeZones.EmptyMembership",
                    "Source zones have no member plants."));
        }

        // 4. Dung thong tin zone dau tien lam base cho zone moi
        var baseZone = zones[0];
        var newZoneId = Guid.NewGuid();
        var newZoneKey = Guid.NewGuid();
        var mergedProposalId = $"merge_{string.Join("_", zoneIdArray.Select(z => z.ToString("N")[..8]))}_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";

        // 5. Serialize geometry sang WKT de chen vao PostGIS
        var wktWriter = new WKTWriter();
        var geometryWkt = wktWriter.Write(request.MergedGeometry);

        var evidenceDoc = JsonSerializer.Serialize(new
        {
            merge_source_zone_ids = zoneIdArray,
            merged_zone_count = zoneIdArray.Length,
            total_trees = allMembers.Count,
            merged_at = DateTimeOffset.UtcNow
        });

        var recommendationDoc = JsonSerializer.Serialize(new[]
        {
            new
            {
                treatment_type = "MERGED_ZONE_REVIEW",
                action = "Kiem tra lai vung benh sau khi gop",
                note = $"Vung duoc gop tu {zoneIdArray.Length} vung nguon, tong {allMembers.Count} cay"
            }
        });

        // 6. INSERT zone moi
        await zoneStore.AddMergedZoneAsync(
            newZoneId, newZoneKey, baseZone, request.FarmId, mergedProposalId,
            geometryWkt, recommendationDoc, evidenceDoc, cancellationToken);

        // 7. INSERT memberships cho zone moi
        foreach (var (plantId, confidence) in allMembers)
        {
            await zoneStore.AddMembershipAsync(newZoneId, request.FarmId, plantId, 1, confidence, cancellationToken);
        }

        // 8. Chuyen trang thai source zones sang REJECTED de ghi nhan lich su (khong DELETE vi DB chan trigger enforce_disease_zone_history)
        foreach (var zid in zoneIdArray)
        {
            await zoneStore.RejectMergedSourceAsync(zid, newZoneId, cancellationToken);
        }

        logger.LogInformation(
            "Merged {Count} zones into new zone {NewZoneId} for farm {FarmId}. Total trees: {Trees}",
            zoneIdArray.Length, newZoneId, request.FarmId, allMembers.Count);

        return Result.Success(new MergeDiseaseZonesResult(
            newZoneId,
            allMembers.Count,
            zoneIdArray.Length));
    }
}

