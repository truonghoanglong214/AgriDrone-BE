using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class LegacyPlantHealthPlantStore(MissionsDbContext dbContext) : ILegacyPlantHealthPlantStore
{
    public Task<List<Guid>> ListEnclosedPlantIdsAsync(Guid farmId, string geometryWkt, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<Guid>(@"
            SELECT p.id AS ""Value""
            FROM plant.plants p
            WHERE p.farm_id = {0}
              AND p.lifecycle_status = 'ACTIVE'::system.plant_lifecycle_status
              AND ST_Contains(
                    ST_SetSRID(ST_GeomFromText({1}), 4326),
                    p.location
                  )",
            farmId, geometryWkt)
            .ToListAsync(cancellationToken);

    public Task UpdateConditionAsync(string conditionCode, Guid missionId, Guid? suggestedPlantId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE plant.condition_detections cd
            SET condition_id = (
                SELECT id FROM plant.plant_conditions
                WHERE code = {conditionCode}
                AND is_active = true LIMIT 1
            )
            FROM plant.plant_scans ps
            WHERE cd.plant_scan_id = ps.id
              AND ps.mission_id = {missionId}
              AND ps.plant_id = {suggestedPlantId}
              AND cd.condition_id IS NOT NULL",
            cancellationToken);

    public Task UpdatePlantHealthAsync(Guid plantId, Guid farmId, string healthCode, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE plant.plants
            SET current_health_level_id = (
                SELECT id FROM plant.health_levels WHERE code = {healthCode} LIMIT 1
            ), last_inspected_at = {now}, updated_at = {now}
            WHERE id = {plantId} AND farm_id = {farmId}",
            cancellationToken);

    public async Task<bool> HasActivePlantAsync(Guid plantId, Guid farmId, CancellationToken cancellationToken) =>
        await dbContext.Database.SqlQueryRaw<int>(@"
            SELECT COUNT(*)::int AS ""Value""
            FROM plant.plants
            WHERE id = {0} AND farm_id = {1}
              AND lifecycle_status = 'ACTIVE'::system.plant_lifecycle_status",
            plantId, farmId)
            .FirstOrDefaultAsync(cancellationToken) > 0;

    public Task UpdateScanHealthAsync(Guid missionId, Guid plantId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            UPDATE plant.plant_scans
            SET overall_health_level_id = (
                SELECT id FROM plant.health_levels WHERE code = 'MODERATE' LIMIT 1
            )
            WHERE mission_id = {missionId} AND plant_id = {plantId}",
            cancellationToken);

    public Task<bool?> CheckLatestApprovedBoundaryAsync(double longitude, double latitude, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<bool?>(@"
            SELECT ST_Covers(fb.geometry, ST_SetSRID(ST_MakePoint({0}, {1}), 4326)) AS ""Value""
            FROM farm.farm_boundaries fb
            WHERE fb.farm_id = {2}
              AND fb.status = 'APPROVED'::system.farm_boundary_status
            ORDER BY fb.version_number DESC
            LIMIT 1",
            longitude, latitude, farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<int> CountActivePlantCodeAsync(Guid farmId, string plantCode, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<int>(@"
            SELECT COUNT(*)::int AS ""Value""
            FROM plant.plants
            WHERE farm_id = {0} AND plant_code = {1}
              AND lifecycle_status = 'ACTIVE'::system.plant_lifecycle_status",
            farmId, plantCode)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid> FindModerateHealthLevelAsync(CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<Guid>(@"
            SELECT id AS ""Value"" FROM plant.health_levels
            WHERE code = 'MODERATE' LIMIT 1")
            .FirstOrDefaultAsync(cancellationToken);

    public Task AddDetectedPlantAsync(
        Guid plantId, Guid farmId, Guid? zoneId, string? plantCode, double longitude, double latitude,
        Guid healthLevelId, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO plant.plants (
                id, farm_id, zone_id, plant_code,
                location, position_source, lifecycle_status,
                current_health_level_id, last_inspected_at,
                created_at, updated_at
            ) VALUES (
                {plantId},
                {farmId},
                {zoneId},
                {plantCode},
                ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326),
                'MANUAL'::system.position_source,
                'ACTIVE'::system.plant_lifecycle_status,
                {healthLevelId},
                {now},
                {now},
                {now}
            )",
            cancellationToken);

    public Task AddRegistrationEventAsync(Guid farmId, Guid plantId, Guid observationId, string? reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO plant.plant_change_events (
                id, farm_id, plant_id, event_type, notes, created_at
            ) VALUES (
                {Guid.NewGuid()},
                {farmId},
                {plantId},
                'MANUAL_REGISTERED'::system.plant_change_event_type,
                {$"[Disease Detection] New plant created from flagged observation {observationId}. Reason: {reason}"},
                {now}
            )",
            cancellationToken);

    public Task AddDetectedPlantScanAsync(
        Guid scanId, Guid farmId, Guid plantId, Guid missionId, DateTimeOffset now, Guid healthLevelId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO plant.plant_scans (
                id, farm_id, plant_id, mission_id,
                observed_at, source, overall_health_level_id,
                created_at, server_received_at
            ) VALUES (
                {scanId},
                {farmId},
                {plantId},
                {missionId},
                {now},
                'DRONE_AI'::system.scan_source,
                {healthLevelId},
                {now}, {now}
            )",
            cancellationToken);
}
