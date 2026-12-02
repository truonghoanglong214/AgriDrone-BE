using AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class LegacyPlantHealthZoneStore(MissionsDbContext dbContext) : ILegacyPlantHealthZoneStore
{
    public Task<MergeZoneData?> FindMergeSourceAsync(Guid zoneId, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<MergeZoneData>(@"
            SELECT id AS ""Id"", farm_id AS ""FarmId"",
                   survey_order_id AS ""SurveyOrderId"",
                   survey_result_id AS ""SurveyResultId"",
                   farm_boundary_version_id AS ""FarmBoundaryVersionId"",
                   farm_base_map_version_id AS ""FarmBaseMapVersionId"",
                   tenant_id AS ""TenantId"",
                   plant_condition_id AS ""PlantConditionId"",
                   health_level_id AS ""HealthLevelId"",
                   source_handoff_id AS ""SourceHandoffId"",
                   source_proposal_id AS ""SourceProposalId"",
                   status::text AS ""Status""
            FROM plant.disease_zones
            WHERE id = {0} AND farm_id = {1}",
            zoneId, farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<MergeZoneMember>> ListMergeMembersAsync(Guid zoneId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<MergeZoneMember>(@"
            SELECT plant_id AS ""PlantId"", confidence AS ""Confidence""
            FROM plant.disease_zone_memberships
            WHERE disease_zone_id = {0}",
            zoneId)
            .ToListAsync(cancellationToken);

    public Task AddMergedZoneAsync(
        Guid newZoneId, Guid newZoneKey, MergeZoneData baseZone, Guid farmId, string mergedProposalId,
        string geometryWkt, string recommendationDoc, string evidenceDoc, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO plant.disease_zones (
                id, zone_key, version_number, tenant_id, farm_id,
                survey_order_id, survey_result_id, farm_boundary_version_id, farm_base_map_version_id,
                plant_condition_id, health_level_id, source_handoff_id, source_proposal_id,
                proposed_geometry, recommendation_candidates, proposal_evidence,
                current_membership_version, status, recommendations_rejected, created_at, updated_at
            ) VALUES (
                {newZoneId}, {newZoneKey}, 1, {baseZone.TenantId}, {farmId},
                {baseZone.SurveyOrderId}, {baseZone.SurveyResultId},
                {baseZone.FarmBoundaryVersionId}, {baseZone.FarmBaseMapVersionId},
                {baseZone.PlantConditionId}, {baseZone.HealthLevelId},
                {baseZone.SourceHandoffId}, {mergedProposalId},
                ST_SetSRID(ST_GeomFromText({geometryWkt}), 4326),
                {recommendationDoc}::jsonb, {evidenceDoc}::jsonb,
                1, 'PROPOSED'::system.disease_zone_status, false, NOW(), NOW()
            )",
            cancellationToken);

    public Task AddMembershipAsync(Guid zoneId, Guid farmId, Guid plantId, int version, double confidence, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"INSERT INTO plant.disease_zone_memberships (
                id, disease_zone_id, farm_id, plant_id, membership_version, kind, confidence, created_at
            ) VALUES (
                {Guid.NewGuid()}, {zoneId}, {farmId}, {plantId},
                {version}, 'PROPOSED'::system.disease_zone_membership_kind, {confidence}, NOW()
            )",
            cancellationToken);

    public Task RejectMergedSourceAsync(Guid zoneId, Guid newZoneId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE plant.disease_zones
               SET status = 'REJECTED'::system.disease_zone_status,
                   reviewed_by = (SELECT id FROM identity.users LIMIT 1),
                   reviewed_at = NOW(),
                   review_reason = {$"Merged into new zone {newZoneId}"},
                   review_evidence = '{{}}'::jsonb,
                   updated_at = NOW()
               WHERE id = {zoneId} AND status = 'PROPOSED'::system.disease_zone_status",
            cancellationToken);

    public Task<ZoneReviewState?> FindZoneStatusAsync(Guid zoneId, Guid farmId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<ZoneReviewState>(@"
            SELECT id AS ""Id"", status::text AS ""Status"",
                   current_membership_version AS ""CurrentMembershipVersion""
            FROM plant.disease_zones
            WHERE id = {0} AND farm_id = {1}",
            zoneId, farmId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task ApplyReshapedBoundaryAsync(Guid zoneId, string geometryWkt, int newMembershipVersion, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE plant.disease_zones dz
               SET status = 'REVIEWED'::system.disease_zone_status,
                   reviewed_geometry = ST_Intersection(ST_Buffer(fb.geometry, -0.000002), ST_SetSRID(ST_GeomFromText({geometryWkt}), 4326)),
                   current_membership_version = {newMembershipVersion},
                   recommendations_rejected = true,
                   reviewed_by = (SELECT id FROM identity.users LIMIT 1),
                   reviewed_at = NOW(),
                   review_reason = 'Boundary reshaped by manager',
                   review_evidence = '{{}}'::jsonb,
                   updated_at = NOW()
               FROM farm.farm_boundaries fb
               WHERE dz.id = {zoneId} AND fb.id = dz.farm_boundary_version_id",
            cancellationToken);

    public Task<string?> FindProposedGeoJsonAsync(Guid zoneId, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<string>(@"
            SELECT ST_AsGeoJSON(proposed_geometry) AS ""Value""
            FROM plant.disease_zones
            WHERE id = {0}",
            zoneId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<Guid>> ListCurrentMemberIdsAsync(Guid zoneId, int version, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<Guid>(@"
            SELECT plant_id AS ""Value""
            FROM plant.disease_zone_memberships
            WHERE disease_zone_id = {0} AND membership_version = {1}",
            zoneId, version)
            .ToListAsync(cancellationToken);

    public Task ApplyMembershipVersionAsync(Guid zoneId, int version, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlInterpolatedAsync(
            $@"UPDATE plant.disease_zones dz
               SET status = 'REVIEWED'::system.disease_zone_status,
                   reviewed_geometry = ST_Intersection(ST_Buffer(fb.geometry, -0.000002), dz.proposed_geometry),
                   current_membership_version = {version},
                   recommendations_rejected = true,
                   reviewed_by = (SELECT id FROM identity.users LIMIT 1),
                   reviewed_at = NOW(),
                   review_reason = 'Memberships updated by manager',
                   review_evidence = '{{}}'::jsonb,
                   updated_at = NOW()
               FROM farm.farm_boundaries fb
               WHERE dz.id = {zoneId} AND fb.id = dz.farm_boundary_version_id AND dz.status = 'PROPOSED'::system.disease_zone_status",
            cancellationToken);

    public Task<int> CountMembersAsync(Guid zoneId, int version, CancellationToken cancellationToken) =>
        dbContext.Database.SqlQueryRaw<int>(@"
            SELECT COUNT(*)::int AS ""Value""
            FROM plant.disease_zone_memberships
            WHERE disease_zone_id = {0} AND membership_version = {1}",
            zoneId, version)
            .FirstOrDefaultAsync(cancellationToken);
}
