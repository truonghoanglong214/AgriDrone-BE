using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Services;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.GetFarmBaseMaps;

internal sealed class GetFarmBaseMapsQueryHandler(
    IFarmBaseMapQueries mapQueries,
    FarmBaseMapReadAccess readAccess,
    IFarmBaseMapPreviewReader previewReader,
    IFarmBaseMapPlantQueries plantQueries)
    : IRequestHandler<GetFarmBaseMapsQuery, Result<IReadOnlyList<FarmBaseMapSummaryResponse>>>
{
    public async Task<Result<IReadOnlyList<FarmBaseMapSummaryResponse>>> Handle(
        GetFarmBaseMapsQuery request,
        CancellationToken cancellationToken)
    {
        var farm = await mapQueries.FindFarmAsync(request.FarmId, cancellationToken);

        if (farm is null)
        {
            return Result.Failure<IReadOnlyList<FarmBaseMapSummaryResponse>>(
                AppError.NotFound("Farm.NotFound", $"Farm with ID {request.FarmId} was not found."));
        }

        var access = await readAccess.CheckAsync(farm.TenantId, farm.Id, cancellationToken);
        if (!access.IsAllowed)
        {
            return Result.Failure<IReadOnlyList<FarmBaseMapSummaryResponse>>(
                AppError.NotFound("Farm.NotFound", "Farm was not found."));
        }

        var versions = await mapQueries.ListVersionsAsync(
            request.FarmId, access.OtherManagerOrderIds, request.IncludeDraft && access.CanReadDraft,
            newestFirst: true, cancellationToken);

        if (!access.CanReadDraft)
        {
            var readable = new List<FarmBaseMapVersion>(versions.Count);
            foreach (var version in versions)
            {
                if (await previewReader.CanOwnerReadAsync(
                        version.TenantId, version.FarmId, version.SourceSurveyOrderId, version.Id, cancellationToken))
                    readable.Add(version);
            }
            versions = readable;
        }

        if (versions.Count == 0)
        {
            return Result.Success<IReadOnlyList<FarmBaseMapSummaryResponse>>([]);
        }

        // 1. Thống kê số lượng cây đang hoạt động (không tính cây đã xóa) cho từng version
        var countByVersion = await plantQueries.GetActivePoleCountsByVersionAsync(request.FarmId, cancellationToken);

        // 2. Thống kê số lượng biến động thủ công từ bảng phụ plant_change_events cho từng version
        var manualChangesByVersion = await plantQueries.GetManualChangeCountsByVersionAsync(request.FarmId, cancellationToken);

        // 3. Với các bản nháp (Draft), lấy số lượng candidate đã map trong batch
        var draftPoleCounts = await mapQueries.GetDraftCandidateCountsAsync(request.FarmId, cancellationToken);

        foreach (var row in draftPoleCounts)
        {
            if (!countByVersion.TryGetValue(row.VersionId, out var existingCount) || existingCount == 0)
            {
                countByVersion[row.VersionId] = row.Count;
            }
        }

        // 3. Lấy thông tin Mission nguồn nếu có
        var missionIds = versions
            .Where(v => v.SourceMissionId.HasValue)
            .Select(v => v.SourceMissionId!.Value)
            .Distinct()
            .ToList();

        var missionInfoMap = new Dictionary<Guid, MissionInfoRow>();
        if (missionIds.Count > 0)
        {
            var missions = await mapQueries.GetFarmMissionsAsync(request.FarmId, cancellationToken);

            missionInfoMap = missions.ToDictionary(m => m.Id, m => m);
        }

        var results = new List<FarmBaseMapSummaryResponse>(versions.Count);
        foreach (var v in versions)
        {
            MissionInfoRow? missionInfo = null;
            if (v.SourceMissionId.HasValue)
            {
                missionInfoMap.TryGetValue(v.SourceMissionId.Value, out missionInfo);
            }

            var preview = v.SourceMissionId.HasValue
                ? await previewReader.GetAsync(v.TenantId, v.FarmId, v.SourceMissionId.Value, cancellationToken)
                : null;

            var totalPoles = countByVersion.GetValueOrDefault(v.Id, 0);
            var manualChangesCount = manualChangesByVersion.GetValueOrDefault(v.Id, 0);

            results.Add(new FarmBaseMapSummaryResponse(
                VersionId: v.Id,
                FarmId: v.FarmId,
                VersionNumber: v.VersionNumber,
                Status: v.Status.ToString().ToUpperInvariant(),
                SourceMissionId: v.SourceMissionId,
                SourceMissionCode: missionInfo?.MissionCode,
                FlightDate: missionInfo?.StartedAt ?? missionInfo?.ScheduledAt ?? v.CreatedAt,
                SourceSurveyOrderId: v.SourceSurveyOrderId,
                FarmBoundaryVersionId: v.FarmBoundaryVersionId,
                GridBearingDeg: v.GridBearingDeg,
                RowSpacingM: v.RowSpacingM,
                PlantSpacingM: v.PlantSpacingM,
                TotalPoles: totalPoles,
                PreviewUrl: preview?.Url,
                PublishedAt: v.PublishedAt,
                PublishedBy: v.PublishedBy,
                CreatedAt: v.CreatedAt,
                ManualChangesCount: manualChangesCount));
        }

        return Result.Success<IReadOnlyList<FarmBaseMapSummaryResponse>>(results);
    }
}

