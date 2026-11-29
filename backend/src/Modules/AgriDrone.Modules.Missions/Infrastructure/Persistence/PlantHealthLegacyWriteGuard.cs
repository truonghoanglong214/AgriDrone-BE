using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal static class PlantHealthLegacyWriteGuard
{
    public static Task<string?> GetRequiredOrderReviewAsync(
        MissionsDbContext db, Guid observationId, Guid farmId, CancellationToken token) =>
        db.Database.SqlQuery<string?>($"""
            SELECT CASE
                WHEN survey_order.scope = 'V3'::system.contract_scope THEN 'V3'
                WHEN job.job_type = 'DISEASE_DETECTION' AND job.parameters ? 'SourceVersion' THEN 'V4'
                ELSE NULL
            END AS "Value"
            FROM mission.mission_plant_observations observation
            JOIN mission.drone_missions mission
              ON mission.id = observation.mission_id AND mission.farm_id = observation.farm_id
            LEFT JOIN survey.survey_orders survey_order
              ON survey_order.id = mission.survey_order_id
             AND survey_order.farm_id = mission.farm_id AND survey_order.tenant_id = mission.tenant_id
            LEFT JOIN mission.ai_processing_jobs job ON job.id = observation.ai_job_id
            WHERE observation.id = {observationId} AND observation.farm_id = {farmId}
            """).SingleOrDefaultAsync(token);
}
