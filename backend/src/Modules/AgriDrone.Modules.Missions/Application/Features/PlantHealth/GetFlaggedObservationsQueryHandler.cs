using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.PlantHealth;

/// <summary>
/// UC-29 (GET): Lay danh sach observation bi co PENDING (cay lech toa do > 2.5m,
/// chua gan duoc vao cay nao) de Manager xu ly trong tab "Flagged Locations".
/// </summary>
internal sealed class GetFlaggedObservationsQueryHandler(
    MissionsDbContext dbContext,
    ISystemManagerAccessService managerAccessService,
    IObjectStorage objectStorage,
    ILogger<GetFlaggedObservationsQueryHandler> logger)
    : IRequestHandler<GetFlaggedObservationsQuery, Result<GetFlaggedObservationsResult>>
{
    private sealed record FlaggedRow(
        Guid ObservationId,
        Guid MissionId,
        double? DetectedLat,
        double? DetectedLon,
        double? GpsDistanceMeters,
        double? DetectionConfidence,
        string? MatchingParametersJson,
        Guid? SuggestedPlantId);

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

        var rows = await dbContext.Database.SqlQuery<FlaggedRow>($"""
            SELECT
                observation.id AS "ObservationId",
                observation.mission_id AS "MissionId",
                ST_Y(observation.detected_location::geometry) AS "DetectedLat",
                ST_X(observation.detected_location::geometry) AS "DetectedLon",
                observation.gps_distance_m AS "GpsDistanceMeters",
                observation.detection_confidence AS "DetectionConfidence",
                observation.matching_parameters::text AS "MatchingParametersJson",
                observation.suggested_plant_id AS "SuggestedPlantId"
            FROM mission.mission_plant_observations observation
            JOIN mission.drone_missions mission
              ON mission.id = observation.mission_id AND mission.farm_id = observation.farm_id
            LEFT JOIN survey.survey_orders survey_order
              ON survey_order.id = mission.survey_order_id
             AND survey_order.farm_id = mission.farm_id AND survey_order.tenant_id = mission.tenant_id
            LEFT JOIN identity.farm_manager_assignments assignment
              ON assignment.farm_id = mission.farm_id AND assignment.tenant_id = mission.tenant_id
             AND assignment.ended_at IS NULL
            WHERE mission.farm_id = {request.FarmId} AND mission.tenant_id = {tenantId}
              AND observation.review_status = 'PENDING'::system.observation_review_status
              AND COALESCE(survey_order.assigned_system_manager_profile_id, assignment.system_manager_profile_id) = {managerProfileId}
            ORDER BY observation.created_at DESC
            """).ToListAsync(cancellationToken);

        // Link ảnh ký mới mỗi lần đọc; FE dùng 2 trường này thay vì crop_image_url trong MatchingParametersJson.
        var imageIds = rows.ToDictionary(r => r.ObservationId, r => ObservationImageLinks.MediaIds(r.MatchingParametersJson));
        var signedImages = await ObservationImageLinks.CreateAsync(
            dbContext, objectStorage, request.FarmId, imageIds.Values, logger, cancellationToken);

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

