using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Queries;

internal sealed class PlantHealthReadQueries(MissionsDbContext dbContext) : IPlantHealthReadQueries
{
    public Task<bool> IsLatestPublishedResultWithdrawnAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<bool>(
            @"SELECT (invalidated_at IS NOT NULL) AS ""Value""
              FROM survey.survey_results
              WHERE farm_id = {0}
                AND service_type = 'PLANT_HEALTH'::system.survey_service_type
                AND status = 'PUBLISHED'::system.survey_result_status
              ORDER BY published_at DESC
              LIMIT 1",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> HasPendingResultPaymentAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<bool>(
            @"SELECT EXISTS (
                SELECT 1
                FROM survey.survey_orders o
                WHERE o.farm_id = {0}
                  AND o.id IN (
                    (SELECT m.source_survey_order_id FROM farm.farm_base_map_versions m
                     WHERE m.farm_id = o.farm_id AND m.status::text = 'PUBLISHED'
                     ORDER BY m.version_number DESC LIMIT 1),
                    (SELECT r.survey_order_id FROM survey.survey_results r
                     WHERE r.farm_id = o.farm_id AND r.status::text = 'PUBLISHED'
                       AND r.service_type::text = 'PLANT_HEALTH'
                     ORDER BY r.published_at DESC LIMIT 1)
                  )
                  AND UPPER(o.status::text) <> 'CANCELLED'
                  AND (
                    (o.deposit_amount > 0 AND UPPER(o.deposit_payment_status::text) <> 'PAID')
                    OR UPPER(o.status::text) IN (
                        'PENDING_BOUNDARY_VERIFICATION',
                        'AWAITING_BASELINE_APPOINTMENT',
                        'AWAITING_BASELINE_DEPOSIT',
                        'AWAITING_BOUNDARY_CAPTURE',
                        'BASELINE_READY',
                        'BASELINE_IN_PROGRESS',
                        'AWAITING_BASELINE_REVIEW',
                        'AWAITING_PRICING',
                        'AWAITING_PAID_APPOINTMENT',
                        'AWAITING_PAYMENT'
                    )
                    OR (
                        o.final_price IS NOT NULL
                        AND COALESCE(o.remaining_amount, o.final_price) > 0
                        AND NOT EXISTS (
                            SELECT 1
                            FROM survey.survey_payments p
                            WHERE p.survey_order_id = o.id
                              AND (p.purpose IN ('FinalBalance', 'FINAL_BALANCE') OR UPPER(REPLACE(p.purpose::text, '_', '')) = 'FINALBALANCE')
                              AND UPPER(p.status::text) = 'PAID'
                              AND p.amount = COALESCE(o.remaining_amount, o.final_price)
                              AND p.currency = o.currency
                        )
                    )
                  )
              ) AS ""Value""",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<PlantHealthMapVersion?> FindPublishedLegacyMapAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantHealthMapVersion>(
            @"SELECT m.id AS ""Id"", m.tenant_id AS ""TenantId"", m.source_mission_id AS ""SourceMissionId"",
                     m.status::text AS ""Status"", m.grid_bearing_deg AS ""GridBearingDeg"",
                     m.plant_spacing_m AS ""PlantSpacingM"", m.row_spacing_m AS ""RowSpacingM""
              FROM farm.farm_base_map_versions m
              JOIN survey.survey_orders o ON o.id = m.source_survey_order_id
              WHERE m.farm_id = {0}
                AND m.status IN ('PUBLISHED', 'SUPERSEDED')
                AND o.scope = 'LEGACY'::system.contract_scope
              ORDER BY CASE WHEN m.status = 'PUBLISHED' THEN 1 ELSE 2 END, m.created_at DESC
              LIMIT 1",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> HasNonCancelledV3OrderAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<bool>(
            @"SELECT EXISTS (
                SELECT 1
                FROM survey.survey_orders o
                WHERE o.farm_id = {0}
                  AND o.scope = 'V3'::system.contract_scope
                  AND UPPER(o.status::text) <> 'CANCELLED'
              ) AS ""Value""",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<PlantHealthMapPlant>> ListLegacyMapPlantsAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantHealthMapPlant>(
            @"SELECT p.id AS ""Id"", p.plant_code AS ""PlantCode"",
                     p.row_index AS ""RowIndex"", p.column_index AS ""ColumnIndex"",
                     ST_Y(p.location::geometry) AS ""Latitude"",
                     ST_X(p.location::geometry) AS ""Longitude"",
                     p.lifecycle_status::text AS ""LifecycleStatus""
              FROM plant.plants p
              WHERE p.farm_id = {0}
                AND (
                    p.farm_base_map_version_id IS NULL
                    OR EXISTS (
                        SELECT 1
                        FROM farm.farm_base_map_versions m
                        JOIN survey.survey_orders so ON so.id = m.source_survey_order_id
                        WHERE m.id = p.farm_base_map_version_id
                          AND m.status IN ('PUBLISHED', 'SUPERSEDED')
                          AND so.scope = 'LEGACY'::system.contract_scope
                    )
                )
              ORDER BY p.row_index, p.column_index",
            farmId)
            .ToListAsync(cancellationToken);

    public Task<List<PlantHealthMapObservation>> ListLegacyMapObservationsAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantHealthMapObservation>(
            @"SELECT obs.id AS ""Id"", obs.mission_id AS ""MissionId"",
                     COALESCE(obs.resolved_plant_id, obs.suggested_plant_id) AS ""SuggestedPlantId"",
                     obs.detection_confidence AS ""DetectionConfidence"",
                     obs.gps_distance_m AS ""GpsDistanceM"",
                     obs.matching_parameters::text AS ""MatchingParametersJson""
              FROM mission.mission_plant_observations obs
              WHERE obs.farm_id = {0}
                AND obs.review_status::text <> 'REJECTED'
                AND NOT EXISTS (
                    SELECT 1
                    FROM mission.drone_missions dm
                    JOIN survey.survey_orders so ON so.id = dm.survey_order_id
                    WHERE dm.id = obs.mission_id
                      AND so.scope = 'V3'::system.contract_scope
                )
              ORDER BY obs.created_at DESC",
            farmId)
            .ToListAsync(cancellationToken);

    public Task<string?> FindApprovedBoundaryGeoJsonAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<string>(
            @"SELECT ST_AsGeoJSON(geometry) AS ""Value""
              FROM farm.farm_boundaries
              WHERE farm_id = {0} AND status = 'APPROVED'
              ORDER BY reviewed_at DESC NULLS LAST, created_at DESC
              LIMIT 1",
            farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<PlantHealthMapZone>> ListVisibleZonesAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantHealthMapZone>(
            @"SELECT z.id AS ""Id"", z.zone_key AS ""ZoneKey"",
                     z.status::text AS ""Status"",
                     ST_AsGeoJSON(COALESCE(z.reviewed_geometry, z.proposed_geometry)) AS ""GeometryGeoJson"",
                     z.proposal_evidence::text AS ""ProposalEvidenceJson"",
                     z.recommendation_candidates::text AS ""RecommendationsJson"",
                     pc.code AS ""ConditionCode"", pc.name AS ""ConditionName""
              FROM plant.disease_zones z
              LEFT JOIN plant.plant_conditions pc ON pc.id = z.plant_condition_id
              WHERE z.farm_id = {0} AND z.status != 'REJECTED' AND z.status != 'SUPERSEDED'
                AND NOT EXISTS (
                  SELECT 1 FROM survey.survey_results sr
                  WHERE sr.id = z.survey_result_id AND sr.invalidated_at IS NOT NULL)
              ORDER BY z.created_at DESC",
            farmId)
            .ToListAsync(cancellationToken);

    public Task<List<PlantHealthMapZoneMember>> ListCurrentZoneMembersAsync(Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<PlantHealthMapZoneMember>(
            @"SELECT m.disease_zone_id AS ""ZoneId"", m.plant_id AS ""PlantId"",
                     p.plant_code AS ""PlantCode"", p.row_index AS ""RowIndex"", p.column_index AS ""ColumnIndex"",
                     ST_Y(p.location::geometry) AS ""Latitude"", ST_X(p.location::geometry) AS ""Longitude""
              FROM plant.disease_zone_memberships m
              JOIN plant.disease_zones dz ON dz.id = m.disease_zone_id AND dz.current_membership_version = m.membership_version
              JOIN plant.plants p ON p.id = m.plant_id
              WHERE m.farm_id = {0}",
            farmId)
            .ToListAsync(cancellationToken);

    public Task<List<FlaggedObservationData>> ListFlaggedObservationsAsync(
        Guid farmId, Guid tenantId, Guid managerProfileId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQuery<FlaggedObservationData>($"""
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
            WHERE mission.farm_id = {farmId} AND mission.tenant_id = {tenantId}
              AND observation.review_status = 'PENDING'::system.observation_review_status
              AND COALESCE(survey_order.assigned_system_manager_profile_id, assignment.system_manager_profile_id) = {managerProfileId}
            ORDER BY observation.created_at DESC
            """).ToListAsync(cancellationToken);
}
