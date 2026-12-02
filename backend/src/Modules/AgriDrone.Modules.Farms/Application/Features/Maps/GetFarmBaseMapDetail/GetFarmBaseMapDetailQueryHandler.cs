using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Services;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.GetFarmBaseMapDetail;

internal sealed class GetFarmBaseMapDetailQueryHandler(
    IFarmBaseMapQueries mapQueries,
    FarmBaseMapReadAccess readAccess,
    IFarmBaseMapPreviewReader previewReader,
    IFarmBaseMapDetailQueries detailQueries)
    : IRequestHandler<GetFarmBaseMapDetailQuery, Result<FarmBaseMapDetailResponse>>
{
    public async Task<Result<FarmBaseMapDetailResponse>> Handle(
        GetFarmBaseMapDetailQuery request,
        CancellationToken cancellationToken)
    {
        var version = await mapQueries.FindVersionAsync(request.FarmId, request.VersionId, cancellationToken);

        if (version is null)
        {
            return Result.Failure<FarmBaseMapDetailResponse>(
                AppError.NotFound("FarmBaseMapVersion.NotFound", $"Base map version {request.VersionId} not found for this farm."));
        }

        var access = await readAccess.CheckAsync(version.TenantId, version.FarmId, cancellationToken);
        if (!access.IsAllowed ||
            (version.Status == FarmBaseMapStatus.Draft && !access.CanReadDraft) ||
            (version.PublishedAt is null && access.OtherManagerOrderIds.Contains(version.SourceSurveyOrderId)))
        {
            return Result.Failure<FarmBaseMapDetailResponse>(
                AppError.NotFound("FarmBaseMapVersion.NotFound", "Base map version not found for this farm."));
        }

        if (!access.CanReadDraft && !await previewReader.CanOwnerReadAsync(
                version.TenantId, version.FarmId, version.SourceSurveyOrderId, version.Id, cancellationToken))
        {
            return Result.Failure<FarmBaseMapDetailResponse>(AppError.Conflict(
                "FarmBaseMapVersion.PaymentRequired", "Reviewed survey results remain locked until final settlement."));
        }

        // 1. Ranh giới Farm Boundary GeoJSON
        string? boundaryGeoJson = null;
        if (version.FarmBoundaryVersionId.HasValue)
        {
            boundaryGeoJson = await detailQueries.FindBoundaryGeoJsonAsync(version.FarmBoundaryVersionId.Value, cancellationToken);
        }

        if (boundaryGeoJson is null)
        {
            boundaryGeoJson = await detailQueries.FindApprovedBoundaryGeoJsonAsync(request.FarmId, cancellationToken);
        }

        // 2. Lấy danh sách cây thuộc version này
        var plantItems = new List<BaseMapPlantItemDto>();

        if (version.Status is FarmBaseMapStatus.InternalApproved or FarmBaseMapStatus.Published or FarmBaseMapStatus.Superseded)
        {
            var v3SnapshotRows = await detailQueries.GetSnapshotPlantsAsync(request.FarmId, version.Id, version.SourceSurveyOrderId, cancellationToken);

            if (v3SnapshotRows.Count > 0)
            {
                plantItems = v3SnapshotRows.Select(p => new BaseMapPlantItemDto(
                    PlantId: p.Id,
                    PlantCode: p.PlantCode,
                    Row: p.RowIndex ?? 0,
                    Col: p.ColumnIndex ?? 0,
                    Lat: p.Latitude,
                    Lon: p.Longitude,
                    LifecycleStatus: p.LifecycleStatus,
                    PlantProfileId: p.PlantProfileId,
                    MappingCandidateId: p.MappingCandidateId)).ToList();
            }
            else
            {
                var plantRows = await detailQueries.GetVersionPlantsAsync(request.FarmId, version.Id, cancellationToken);

                var candidateLinks = await detailQueries.GetCandidateLinksAsync(request.FarmId, version.Id, cancellationToken);

                var candidateByProfile = new Dictionary<Guid, Guid>();
                var candidateByPlant = new Dictionary<Guid, Guid>();
                foreach (var link in candidateLinks)
                {
                    if (link.PlantProfileId.HasValue)
                        candidateByProfile.TryAdd(link.PlantProfileId.Value, link.SourceCandidateId);
                    if (link.TargetPlantId.HasValue)
                        candidateByPlant.TryAdd(link.TargetPlantId.Value, link.SourceCandidateId);
                }

                // Nếu là version cũ đã bị superseded và plant.plants đã chuyển sang map version mới hơn,
                // fallback lấy từ mapping_candidates của batch thuộc version này
                if (plantRows.Count == 0)
                {
                    var candidateRows = await detailQueries.GetHistoricalCandidatesAsync(version.Id, cancellationToken);

                    plantItems = candidateRows.Select(c => new BaseMapPlantItemDto(
                        PlantId: c.CandidateId,
                        PlantCode: $"P-{request.FarmId.ToString()[..4]}-{c.RowIndex ?? 0:D3}-{c.ColumnIndex ?? 0:D3}",
                        Row: c.RowIndex ?? 0,
                        Col: c.ColumnIndex ?? 0,
                        Lat: c.Latitude,
                        Lon: c.Longitude,
                        LifecycleStatus: "HISTORICAL",
                        MappingCandidateId: c.CandidateId)).ToList();
                }
                else
                {
                    plantItems = plantRows.Select(p =>
                    {
                        Guid? candidateId = p.PlantProfileId is Guid profileId && candidateByProfile.TryGetValue(profileId, out var byProfile)
                            ? byProfile
                            : candidateByPlant.TryGetValue(p.Id, out var byPlant)
                                ? byPlant
                                : null;

                        return new BaseMapPlantItemDto(
                            PlantId: p.Id,
                            PlantCode: p.PlantCode,
                            Row: p.RowIndex ?? 0,
                            Col: p.ColumnIndex ?? 0,
                            Lat: p.Latitude,
                            Lon: p.Longitude,
                            LifecycleStatus: p.LifecycleStatus,
                            PlantProfileId: p.PlantProfileId,
                            MappingCandidateId: candidateId);
                    }).ToList();
                }
            }
        }
        else // Draft version: Lấy trực tiếp từ mapping candidate batch
        {
            var candidateRows = await detailQueries.GetDraftCandidatesAsync(version.Id, cancellationToken);

            plantItems = candidateRows.Select(c => new BaseMapPlantItemDto(
                PlantId: c.CandidateId,
                PlantCode: $"CANDIDATE-{c.RowIndex ?? 0:D3}-{c.ColumnIndex ?? 0:D3}",
                Row: c.RowIndex ?? 0,
                Col: c.ColumnIndex ?? 0,
                Lat: c.Latitude,
                Lon: c.Longitude,
                LifecycleStatus: "CANDIDATE")).ToList();
        }

        // 3. Tính toán Bounds bao quát
        MapBoundsDto? bounds = null;
        if (plantItems.Count > 0)
        {
            bounds = new MapBoundsDto(
                MinLat: plantItems.Min(p => p.Lat) - 0.0002,
                MaxLat: plantItems.Max(p => p.Lat) + 0.0002,
                MinLon: plantItems.Min(p => p.Lon) - 0.0002,
                MaxLon: plantItems.Max(p => p.Lon) + 0.0002);
        }

        // 4. Lấy thông tin Mission nguồn
        MissionInfoRow? missionInfo = null;
        if (version.SourceMissionId.HasValue)
        {
            missionInfo = await mapQueries.FindSourceMissionAsync(version.SourceMissionId.Value, cancellationToken);
        }

        // 5. Lấy các sự kiện biến động thủ công từ bảng phụ plant_change_events
        var manualChangeRows = await detailQueries.GetManualChangesAsync(request.FarmId, version.Id, cancellationToken);

        var manualChanges = manualChangeRows.Select(m => new BaseMapManualChangeDto(
            EventId: m.Id,
            PlantId: m.PlantId,
            ChangeType: m.ChangeType,
            Source: m.Source,
            OldRow: m.OldRow,
            NewRow: m.NewRow,
            OldCol: m.OldCol,
            NewCol: m.NewCol,
            OldLat: m.OldLat,
            OldLon: m.OldLon,
            NewLat: m.NewLat,
            NewLon: m.NewLon,
            OldLifecycleStatus: m.OldLifecycleStatus,
            NewLifecycleStatus: m.NewLifecycleStatus,
            Notes: m.Notes,
            CreatedAt: m.CreatedAt)).ToList();

        var preview = version.SourceMissionId.HasValue
            ? await previewReader.GetAsync(version.TenantId, version.FarmId, version.SourceMissionId.Value, cancellationToken)
            : null;

        var activePoles = plantItems.Count(p => p.LifecycleStatus != "REMOVED");

        var response = new FarmBaseMapDetailResponse(
            VersionId: version.Id,
            FarmId: version.FarmId,
            VersionNumber: version.VersionNumber,
            Status: version.Status.ToString().ToUpperInvariant(),
            SourceMissionId: version.SourceMissionId,
            SourceMissionCode: missionInfo?.MissionCode,
            FlightDate: missionInfo?.StartedAt ?? missionInfo?.ScheduledAt ?? version.CreatedAt,
            SourceSurveyOrderId: version.SourceSurveyOrderId,
            FarmBoundaryVersionId: version.FarmBoundaryVersionId,
            BoundaryGeoJson: boundaryGeoJson,
            PreviewUrl: preview?.Url,
            Bounds: preview?.Bounds ?? bounds,
            GridBearingDeg: version.GridBearingDeg,
            RowSpacingM: version.RowSpacingM,
            PlantSpacingM: version.PlantSpacingM,
            TotalPoles: activePoles > 0 ? activePoles : plantItems.Count,
            PublishedAt: version.PublishedAt,
            PublishedBy: version.PublishedBy,
            CreatedAt: version.CreatedAt,
            Plants: plantItems,
            ManualChanges: manualChanges);

        return Result.Success(response);
    }
}

