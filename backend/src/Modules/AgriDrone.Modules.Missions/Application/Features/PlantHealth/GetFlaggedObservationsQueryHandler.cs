using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-29 (GET): Lay danh sach observation bi co PENDING (cay lech toa do > 2.5m,
/// chua gan duoc vao cay nao) de Manager xu ly trong tab "Flagged Locations".
/// </summary>
internal sealed class GetFlaggedObservationsQueryHandler(
    IPlantHealthReadQueries readQueries,
    IMissionMediaQueries mediaQueries,
    ISystemManagerAccessService managerAccessService,
    IObjectStorage objectStorage,
    ILogger<GetFlaggedObservationsQueryHandler> logger)
    : IRequestHandler<GetFlaggedObservationsQuery, Result<GetFlaggedObservationsResult>>
{
    public async Task<Result<GetFlaggedObservationsResult>> Handle(
        GetFlaggedObservationsQuery request,
        CancellationToken cancellationToken)
    {
        var access = await managerAccessService.ResolveAnyFarmOrderOrPrimaryAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed || access.TenantId is not Guid tenantId ||
            access.ManagerProfileId is not Guid managerProfileId)
        {
            return Result.Failure<GetFlaggedObservationsResult>(
                AppError.Forbidden("GetFlaggedObs.FarmAccessDenied", "Access denied."));
        }

        var rows = await readQueries.ListFlaggedObservationsAsync(
            request.FarmId, tenantId, managerProfileId, cancellationToken);

        // Link ảnh ký mới mỗi lần đọc; FE dùng 2 trường này thay vì crop_image_url trong MatchingParametersJson.
        var imageIds = rows.ToDictionary(r => r.ObservationId, r => ObservationImageLinks.MediaIds(r.MatchingParametersJson));
        var signedImages = await ObservationImageLinks.CreateAsync(
            mediaQueries, objectStorage, request.FarmId, imageIds.Values, logger, cancellationToken);

        var items = rows.Select(r =>
            {
                var images = ObservationImageLinks.Resolve(imageIds[r.ObservationId], signedImages);
                return new FlaggedObservationItem(
                    r.ObservationId,
                    r.MissionId,
                    r.DetectedLat,
                    r.DetectedLon,
                    r.GpsDistanceMeters,
                    r.DetectionConfidence,
                    r.MatchingParametersJson,
                    r.SuggestedPlantId,
                    images.CropImageUrl,
                    images.AnnotatedImageUrl);
            })
            .ToList();

        return Result.Success(new GetFlaggedObservationsResult(items));
    }
}

