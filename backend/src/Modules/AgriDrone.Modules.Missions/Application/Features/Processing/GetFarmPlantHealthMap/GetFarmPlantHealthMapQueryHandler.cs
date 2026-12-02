using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.Modules.Missions.Application.Features.PlantHealth;
using AgriDrone.SharedKernel.Application;
using MediatR;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.Processing.GetFarmPlantHealthMap;

internal sealed class GetFarmPlantHealthMapQueryHandler(
    IPlantHealthReadQueries readQueries,
    IMissionMediaQueries mediaQueries,
    IObjectStorage objectStorage,
    ILogger<GetFarmPlantHealthMapQueryHandler> logger)
    : IRequestHandler<GetFarmPlantHealthMapQuery, Result<FarmPlantHealthMapResult>>
{
    private static readonly Dictionary<string, string> ClassTranslations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Disease_Sun_Burn"] = "Cháy Nắng (Sun Burn)",
        ["Disease_White_Spot"] = "Đốm Trắng (White Spot)",
        ["Disease_Soft_Rot"] = "Thối Nhũn (Soft Rot)",
        ["Disease_Brown_Spot"] = "Đốm Nâu (Brown Spot)",
        ["Disease_Anthracnose"] = "Thán Thư (Anthracnose)",
        ["Healthy_Fruit_Green"] = "Quả Thanh Long Xanh Khỏe",
        ["Healthy_Fruit_Damaged"] = "Quả Thanh Long Vết Nhẹ/Lành"
    };

    public async Task<Result<FarmPlantHealthMapResult>> Handle(
        GetFarmPlantHealthMapQuery request,
        CancellationToken cancellationToken)
    {
        try
        {
            var latestResultWithdrawn = await readQueries.IsLatestPublishedResultWithdrawnAsync(request.FarmId, cancellationToken);
            if (latestResultWithdrawn)
            {
                return Result.Failure<FarmPlantHealthMapResult>(AppError.Conflict(
                    "FarmPlantHealthMap.ResultWithdrawn",
                    "The published Plant Health result was withdrawn after a verified owner report."));
            }

            var orderPaymentPending = await readQueries.HasPendingResultPaymentAsync(request.FarmId, cancellationToken);

            if (orderPaymentPending)
            {
                return Result.Failure<FarmPlantHealthMapResult>(AppError.Conflict(
                    "FarmPlantHealthMap.PaymentRequired",
                    "The farm survey results are locked. Please complete the remaining payment to unlock results."));
            }

            // 1. Lấy thông tin bản đồ nền đã công bố của Farm (không rơi về DRAFT/INTERNAL_APPROVED/V3)
            var baseMapRow = await readQueries.FindPublishedLegacyMapAsync(request.FarmId, cancellationToken);

            if (baseMapRow is null)
            {
                var hasUnreleasedV3 = await readQueries.HasNonCancelledV3OrderAsync(request.FarmId, cancellationToken);

                if (hasUnreleasedV3)
                {
                    return Result.Failure<FarmPlantHealthMapResult>(AppError.Conflict(
                        "FarmPlantHealthMap.PaymentRequired",
                        "Reviewed V3 survey results remain locked until settlement and release proof."));
                }
            }

            var resolvedTenantId = request.TenantId ?? baseMapRow?.TenantId ?? Guid.Empty;

            // Sinh URL MinIO cho map_preview.jpg
            string? previewUrl = null;
            if (baseMapRow is not null && resolvedTenantId != Guid.Empty)
            {
                try
                {
                    var storageUri = $"minio://agridrone-media/tenants/{resolvedTenantId:D}/media/{baseMapRow.SourceMissionId:D}/map_preview.jpg";
                    var uri = await objectStorage.CreateDownloadUriAsync(
                        storageUri,
                        TimeSpan.FromHours(24),
                        cancellationToken);
                    previewUrl = uri.ToString();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to create presigned download URI for base map preview");
                    previewUrl = $"http://localhost:9000/agridrone-media/tenants/{resolvedTenantId:D}/media/{baseMapRow.SourceMissionId:D}/map_preview.jpg";
                }
            }

            // 2. Lấy danh sách toàn bộ trụ cây thuộc Farm đã phát hành Legacy (không rò rỉ dữ liệu V3 chưa phát hành)
            var plantRows = await readQueries.ListLegacyMapPlantsAsync(request.FarmId, cancellationToken);

            // 3. Lấy toàn bộ quan sát bệnh & quả thuộc Farm (loại trừ dữ liệu mission thuộc đơn V3 chưa phát hành)
            var obsRows = await readQueries.ListLegacyMapObservationsAsync(request.FarmId, cancellationToken);

            // Nhóm quan sát theo suggested_plant_id
            var obsByPlant = new Dictionary<Guid, List<PlantObservationItemResult>>();
            var diseaseSummary = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            // Link ảnh vết bệnh ký mới mỗi lần đọc (không dùng link ký sẵn 7 ngày lưu trong matching_parameters).
            var imageIds = obsRows.ToDictionary(obs => obs.Id, obs => ObservationImageLinks.MediaIds(obs.MatchingParametersJson));
            var signedImages = await ObservationImageLinks.CreateAsync(
                mediaQueries, objectStorage, request.FarmId, imageIds.Values, logger, cancellationToken);

            foreach (var obs in obsRows)
            {
                var className = "Unknown";
                string? imageName = null;
                var images = ObservationImageLinks.Resolve(imageIds[obs.Id], signedImages);
                string? detectionId = null;

                if (!string.IsNullOrWhiteSpace(obs.MatchingParametersJson))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(obs.MatchingParametersJson);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("class_name", out var pCls)) className = pCls.GetString() ?? "Unknown";
                        if (root.TryGetProperty("image_name", out var pImg)) imageName = pImg.GetString();
                        if (root.TryGetProperty("detection_id", out var pDet)) detectionId = pDet.GetString();
                    }
                    catch (Exception jsonEx)
                    {
                        logger.LogWarning(jsonEx, "Failed to parse matching_parameters JSON for observation {ObsId}", obs.Id);
                    }
                }

                diseaseSummary[className] = diseaseSummary.GetValueOrDefault(className, 0) + 1;

                var obsItem = new PlantObservationItemResult(
                    Id: obs.Id,
                    MissionId: obs.MissionId,
                    ClassName: className,
                    ClassNameVi: ClassTranslations.GetValueOrDefault(className, className),
                    Confidence: (double)(obs.DetectionConfidence ?? 0m),
                    GpsDistanceM: (double)(obs.GpsDistanceM ?? 0m),
                    ImageName: imageName,
                    CropImageUrl: images.CropImageUrl,
                    AnnotatedImageUrl: images.AnnotatedImageUrl,
                    DetectionId: detectionId);

                if (obs.SuggestedPlantId.HasValue)
                {
                    var pId = obs.SuggestedPlantId.Value;
                    if (!obsByPlant.TryGetValue(pId, out var list))
                    {
                        list = [];
                        obsByPlant[pId] = list;
                    }
                    list.Add(obsItem);
                }
            }

            // 4. Tổng hợp trạng thái 3 nhóm màu cho từng cây
            var normalCount = 0;
            var healthyFruitCount = 0;
            var diseaseCount = 0;
            var plantResults = new List<PlantHealthItemResult>(plantRows.Count);

            foreach (var plant in plantRows)
            {
                var pObservations = obsByPlant.GetValueOrDefault(plant.Id, []);

                var hasDisease = pObservations.Any(o => !o.ClassName.StartsWith("Healthy", StringComparison.OrdinalIgnoreCase));
                var hasHealthy = pObservations.Any(o => o.ClassName.StartsWith("Healthy", StringComparison.OrdinalIgnoreCase));

                string healthStatus;
                if (hasDisease)
                {
                    healthStatus = "DISEASE";
                    diseaseCount++;
                }
                else if (hasHealthy)
                {
                    healthStatus = "HEALTHY_FRUIT";
                    healthyFruitCount++;
                }
                else
                {
                    healthStatus = "NORMAL";
                    normalCount++;
                }

                plantResults.Add(new PlantHealthItemResult(
                    Id: plant.Id,
                    PlantCode: plant.PlantCode,
                    Row: plant.RowIndex ?? 0,
                    Col: plant.ColumnIndex ?? 0,
                    Lat: plant.Latitude,
                    Lon: plant.Longitude,
                    LifecycleStatus: plant.LifecycleStatus ?? "ACTIVE",
                    HealthStatus: healthStatus,
                    Observations: pObservations));
            }

            // 5. Tọa độ ranh giới bao phủ (bounds): Ưu tiên lấy trực tiếp từ metadata.json của GeoTIFF gốc
            MapBoundsResult? bounds = null;
            if (baseMapRow is not null && resolvedTenantId != Guid.Empty)
            {
                try
                {
                    var metaUri = $"minio://agridrone-media/tenants/{resolvedTenantId:D}/media/{baseMapRow.SourceMissionId:D}/metadata.json";
                    await objectStorage.ReadAsync(metaUri, async (stream, ct) =>
                    {
                        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                        if (doc.RootElement.TryGetProperty("bounds", out var b))
                        {
                            var minLat = b.GetProperty("min_lat").GetDouble();
                            var maxLat = b.GetProperty("max_lat").GetDouble();
                            var minLon = b.GetProperty("min_lon").GetDouble();
                            var maxLon = b.GetProperty("max_lon").GetDouble();
                            bounds = new MapBoundsResult(minLat, maxLat, minLon, maxLon);
                        }
                    }, cancellationToken);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to read orthophoto bounds from metadata.json for mission {MissionId}", baseMapRow.SourceMissionId);
                }
            }

            if (bounds is null && plantRows.Count > 0)
            {
                bounds = new MapBoundsResult(
                    MinLat: plantRows.Min(p => p.Latitude) - 0.0002,
                    MaxLat: plantRows.Max(p => p.Latitude) + 0.0002,
                    MinLon: plantRows.Min(p => p.Longitude) - 0.0002,
                    MaxLon: plantRows.Max(p => p.Longitude) + 0.0002);
            }

            // 6. Lấy ranh giới trang trại đã duyệt (APPROVED boundary)
            string? boundaryGeoJson = null;
            try
            {
                boundaryGeoJson = await readQueries.FindApprovedBoundaryGeoJsonAsync(request.FarmId, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to load approved boundary GeoJSON for farm {FarmId}", request.FarmId);
            }

            BaseMapInfoResult? baseMapInfo = null;
            if (baseMapRow is not null)
            {
                baseMapInfo = new BaseMapInfoResult(
                    SourceMissionId: baseMapRow.SourceMissionId,
                    Status: baseMapRow.Status,
                    PreviewUrl: previewUrl,
                    Bounds: bounds,
                    GridBearingDeg: baseMapRow.GridBearingDeg ?? 0.0,
                    PlantSpacingM: baseMapRow.PlantSpacingM ?? 2.7,
                    RowSpacingM: baseMapRow.RowSpacingM ?? 2.8);
            }

            var summary = new PlantHealthSummaryResult(
                TotalPlants: plantResults.Count,
                NormalPlants: normalCount,
                HealthyFruitPlants: healthyFruitCount,
                DiseasePlants: diseaseCount,
                DiseaseBreakdown: diseaseSummary);

            // 7. Lấy danh sách Ổ dịch (Disease Zones) của Farm
            var zoneResults = new List<DiseaseZoneItemResult>();
            try
            {
                var zoneRows = await readQueries.ListVisibleZonesAsync(request.FarmId, cancellationToken);

                if (zoneRows.Count > 0)
                {
                    var memberRows = await readQueries.ListCurrentZoneMembersAsync(request.FarmId, cancellationToken);

                    var membersByZone = memberRows
                        .GroupBy(m => m.ZoneId)
                        .ToDictionary(g => g.Key, g => g.ToList());

                    foreach (var z in zoneRows)
                    {
                        var alertType = "HIGH_DENSITY_OUTBREAK";
                        string? diseaseName = null;
                        string? diseaseNameVi = null;
                        var totalTrees = 0;
                        var centerLat = 0.0;
                        var centerLon = 0.0;
                        var radiusMeters = 0.0;
                        var breakdown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                        if (!string.IsNullOrEmpty(z.ProposalEvidenceJson))
                        {
                            try
                            {
                                using var doc = JsonDocument.Parse(z.ProposalEvidenceJson);
                                var root = doc.RootElement;
                                if (root.TryGetProperty("alert_type", out var pType)) alertType = pType.GetString() ?? alertType;
                                if (root.TryGetProperty("disease_name", out var pDName)) diseaseName = pDName.GetString();
                                if (root.TryGetProperty("disease_name_vi", out var pDVi)) diseaseNameVi = pDVi.GetString();
                                if (root.TryGetProperty("total_trees", out var pTot)) totalTrees = pTot.GetInt32();
                                if (root.TryGetProperty("radius_meters", out var pRad)) radiusMeters = pRad.GetDouble();
                                if (root.TryGetProperty("center", out var pCenter))
                                {
                                    if (pCenter.TryGetProperty("lat", out var pLat)) centerLat = pLat.GetDouble();
                                    if (pCenter.TryGetProperty("lon", out var pLon)) centerLon = pLon.GetDouble();
                                }
                                if (root.TryGetProperty("disease_breakdown", out var pBk) && pBk.ValueKind == JsonValueKind.Object)
                                {
                                    foreach (var prop in pBk.EnumerateObject())
                                    {
                                        breakdown[prop.Name] = prop.Value.GetInt32();
                                    }
                                }
                            }
                            catch
                            {
                            }
                        }

                        var treeItems = membersByZone.TryGetValue(z.Id, out var mList)
                            ? mList.Select(m => new DiseaseZoneTreeItemResult(m.PlantId, m.PlantCode, m.RowIndex ?? 0, m.ColumnIndex ?? 0, m.Latitude, m.Longitude)).ToList()
                            : new List<DiseaseZoneTreeItemResult>();

                        totalTrees = treeItems.Count > 0 ? treeItems.Count : totalTrees;
                        if (centerLat == 0.0 && treeItems.Count > 0)
                        {
                            centerLat = treeItems.Average(t => t.Lat);
                            centerLon = treeItems.Average(t => t.Lon);
                        }

                        zoneResults.Add(new DiseaseZoneItemResult(
                            Id: z.Id,
                            ZoneKey: z.ZoneKey,
                            Status: z.Status,
                            AlertType: alertType,
                            DiseaseName: diseaseName ?? z.ConditionCode,
                            DiseaseNameVi: diseaseNameVi ?? z.ConditionName,
                            TotalTrees: totalTrees,
                            CenterLat: centerLat,
                            CenterLon: centerLon,
                            RadiusMeters: radiusMeters,
                            GeometryGeoJson: z.GeometryGeoJson,
                            DiseaseBreakdown: breakdown,
                            Trees: treeItems));
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to load disease zones for farm {FarmId}", request.FarmId);
            }

            return Result.Success(new FarmPlantHealthMapResult(
                FarmId: request.FarmId,
                TenantId: resolvedTenantId,
                BaseMap: baseMapInfo,
                Summary: summary,
                Plants: plantResults,
                BoundaryGeoJson: boundaryGeoJson,
                Zones: zoneResults));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to get plant health map for farm {FarmId}", request.FarmId);
            return Result.Failure<FarmPlantHealthMapResult>(AppError.Failure(
                "FarmPlantHealthMap.QueryFailed",
                $"Lỗi truy vấn dữ liệu sức khỏe cây cho nông trại: {ex.Message}"));
        }
    }
}

