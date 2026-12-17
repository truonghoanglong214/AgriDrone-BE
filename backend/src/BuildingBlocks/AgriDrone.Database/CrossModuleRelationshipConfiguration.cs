using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Farms.Domain.Zones;
using AgriDrone.Modules.Identity.Domain.FarmMemberships;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Identity.Domain.ZoneAssignments;
using AgriDrone.Modules.Missions.Domain.Drones;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Plants.Domain.Conditions;
using AgriDrone.Modules.Plants.Domain.Changes;
using AgriDrone.Modules.Plants.Domain.DiseaseZones;
using AgriDrone.Modules.Plants.Domain.Mapping;
using AgriDrone.Modules.Plants.Domain.Plants;
using AgriDrone.Modules.Plants.Domain.Scans;
using AgriDrone.Modules.Plants.Domain.Verifications;
using AgriDrone.Modules.Plants.Domain.Recommendations;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database;

internal static class CrossModuleRelationshipConfiguration
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        ConfigureIdentityAndFarms(modelBuilder);
        ConfigureMissions(modelBuilder);
        ConfigurePlants(modelBuilder);
        ConfigureDiseaseZones(modelBuilder);
        ConfigureSurveys(modelBuilder);
        ConfigureNotificationsAndAudit(modelBuilder);
    }

    private static void ConfigureIdentityAndFarms(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Farm>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(farm => farm.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farms_tenants_tenant_id");

        modelBuilder.Entity<FarmMembership>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(membership => new
            {
                membership.FarmId,
                membership.TenantId
            })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_farm_memberships_farms_same_tenant");

        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(assignment => new
            {
                assignment.FarmId,
                assignment.TenantId
            })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_manager_assignments_farms_same_tenant");

        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(assignment => assignment.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_manager_assignments_users_assigned_by");

        modelBuilder.Entity<FarmManagerAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(assignment => assignment.EndedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_manager_assignments_users_ended_by");

        modelBuilder.Entity<ZoneAssignment>()
            .HasOne<FarmZone>()
            .WithMany()
            .HasForeignKey(assignment => new { assignment.ZoneId, assignment.FarmId })
            .HasPrincipalKey(zone => new { zone.Id, zone.FarmId })
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_zone_assignments_zones_same_farm");

        modelBuilder.Entity<Farm>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(farm => farm.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farms_users_created_by");

        modelBuilder.Entity<FarmZone>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(zone => zone.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_zones_users_created_by");

        modelBuilder.Entity<FarmBoundary>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(boundary => boundary.SubmittedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_boundaries_users_submitted_by");

        modelBuilder.Entity<FarmBoundary>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(boundary => boundary.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_boundaries_users_reviewed_by");

        modelBuilder.Entity<BoundaryException>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(boundaryException => boundaryException.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_boundary_exceptions_users_reviewed_by");
    }

    private static void ConfigureMissions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ZoneMapVersion>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(mapVersion => new { mapVersion.SourceMissionId, mapVersion.FarmId })
            .HasPrincipalKey(mission => new { mission.Id, mission.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_zone_map_versions_source_mission_same_farm");

        modelBuilder.Entity<ZoneMapVersion>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(mapVersion => mapVersion.ConfirmedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_zone_map_versions_users_confirmed_by");

        modelBuilder.Entity<DroneMission>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(mission => new { mission.FarmId, mission.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_drone_missions_farms_same_tenant");

        modelBuilder.Entity<DroneMission>()
            .HasOne<FarmZone>()
            .WithMany()
            .HasForeignKey(mission => new { mission.ZoneId, mission.FarmId })
            .HasPrincipalKey(zone => new { zone.Id, zone.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_drone_missions_zone_same_farm");

        modelBuilder.Entity<DroneMission>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(mission => mission.PilotUserId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_drone_missions_users_pilot_user_id");

        modelBuilder.Entity<DroneMission>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(mission => mission.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_drone_missions_users_created_by");

        modelBuilder.Entity<MediaAsset>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(media => media.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_media_assets_tenants_tenant_id");

        modelBuilder.Entity<MediaAsset>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(media => new { media.FarmId, media.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_media_assets_farms_same_tenant");

        modelBuilder.Entity<MediaAsset>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(media => media.UploadedBy)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_media_assets_users_uploaded_by");

        modelBuilder.Entity<AiThresholdProfile>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(profile => profile.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_ai_threshold_profiles_users_created_by");

        modelBuilder.Entity<AiDetectionThreshold>()
            .HasOne<PlantCondition>()
            .WithMany()
            .HasForeignKey(threshold => threshold.ConditionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_ai_detection_thresholds_conditions_condition_id");

        modelBuilder.Entity<MissionPlantObservation>()
            .HasOne<Plant>()
            .WithMany()
            .HasForeignKey(observation => new
            {
                observation.SuggestedPlantId,
                observation.FarmId
            })
            .HasPrincipalKey(plant => new { plant.Id, plant.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_observation_suggested_plant_same_farm");

        modelBuilder.Entity<MissionPlantObservation>()
            .HasOne<Plant>()
            .WithMany()
            .HasForeignKey(observation => new
            {
                observation.ResolvedPlantId,
                observation.FarmId
            })
            .HasPrincipalKey(plant => new { plant.Id, plant.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_observation_resolved_plant_same_farm");

        modelBuilder.Entity<MissionPlantObservation>()
            .HasOne<ZoneMapVersion>()
            .WithMany()
            .HasForeignKey(observation => new { observation.MapVersionId, observation.FarmId })
            .HasPrincipalKey(mapVersion => new { mapVersion.Id, mapVersion.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_observations_map_versions_same_farm");

        modelBuilder.Entity<ObservationMatchCandidate>()
            .HasOne<Plant>()
            .WithMany()
            .HasForeignKey(candidate => new { candidate.PlantId, candidate.FarmId })
            .HasPrincipalKey(plant => new { plant.Id, plant.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_match_candidates_plants_same_farm");

        modelBuilder.Entity<MissionPlantObservation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(observation => observation.ReviewedBy)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_observations_users_reviewed_by");
    }

    private static void ConfigurePlants(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Plant>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(plant => plant.FarmId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plants_farms_farm_id");

        modelBuilder.Entity<Plant>()
            .HasOne<FarmZone>()
            .WithMany()
            .HasForeignKey(plant => new { plant.ZoneId, plant.FarmId })
            .HasPrincipalKey(zone => new { zone.Id, zone.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plants_zone_same_farm");

        modelBuilder.Entity<Plant>()
            .HasOne<ZoneMapVersion>()
            .WithMany()
            .HasForeignKey(plant => new
            {
                plant.CurrentMapVersionId,
                plant.ZoneId,
                plant.FarmId
            })
            .HasPrincipalKey(mapVersion => new
            {
                mapVersion.Id,
                mapVersion.ZoneId,
                mapVersion.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plants_current_map_version_same_zone");

        modelBuilder.Entity<Plant>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(plant => new
            {
                plant.FarmBaseMapVersionId,
                plant.FarmId
            })
            .HasPrincipalKey(mapVersion => new
            {
                mapVersion.Id,
                mapVersion.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plants_farm_base_map_version_same_farm");

        modelBuilder.Entity<FarmZonePlantMembership>()
            .HasOne<Plant>()
            .WithMany()
            .HasForeignKey(membership => new
            {
                membership.PlantId,
                membership.FarmId
            })
            .HasPrincipalKey(plant => new { plant.Id, plant.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName(
                "fk_farm_zone_plant_memberships_plant_same_farm");

        modelBuilder.Entity<FarmZonePlantMembership>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(membership => membership.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName(
                "fk_farm_zone_plant_memberships_users_assigned_by");

        modelBuilder.Entity<Plant>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(plant => plant.CreatedFromMissionId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_plants_missions_created_from_mission_id");

        modelBuilder.Entity<PlantChangeEvent>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(changeEvent => new { changeEvent.MissionId, changeEvent.FarmId })
            .HasPrincipalKey(mission => new { mission.Id, mission.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_change_event_mission_same_farm");

        modelBuilder.Entity<PlantChangeEvent>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(changeEvent => changeEvent.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_change_events_users_created_by");

        modelBuilder.Entity<PlantChangeEvent>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(changeEvent => changeEvent.ReviewedBy)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_plant_change_events_users_reviewed_by");

        modelBuilder.Entity<PlantProfileObservation>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(obs => new { obs.SurveyOrderId, obs.TenantId, obs.FarmId })
            .HasPrincipalKey(order => new { order.Id, order.TenantId, order.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_profile_observations_survey_order");

        modelBuilder.Entity<PlantProfileObservation>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(obs => new { obs.FarmBaseMapVersionId, obs.TenantId, obs.FarmId })
            .HasPrincipalKey(map => new { map.Id, map.TenantId, map.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_profile_observations_base_map_version");

        ConfigurePlantInventoryChangeReports(modelBuilder);

        modelBuilder.Entity<PlantScan>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(scan => new { scan.MissionId, scan.FarmId })
            .HasPrincipalKey(mission => new { mission.Id, mission.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_scan_mission_same_farm");

        modelBuilder.Entity<PlantScan>()
            .HasOne<AiProcessingJob>()
            .WithMany()
            .HasForeignKey(scan => scan.AiJobId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_plant_scans_ai_jobs_ai_job_id");

        modelBuilder.Entity<PlantScan>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(scan => scan.CreatedBy)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_plant_scans_users_created_by");

        modelBuilder.Entity<PlantScanMedia>()
            .HasOne<MediaAsset>()
            .WithMany()
            .HasForeignKey(media => media.MediaId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_scan_media_media_assets_media_id");

        modelBuilder.Entity<ConditionDetection>()
            .HasOne<AiModelVersion>()
            .WithMany()
            .HasForeignKey(detection => detection.ModelVersionId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_condition_detections_ai_models_model_version_id");

        modelBuilder.Entity<ConditionDetection>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(detection => detection.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_condition_detections_users_created_by");

        modelBuilder.Entity<ConditionLesion>()
            .HasOne<MediaAsset>()
            .WithMany()
            .HasForeignKey(lesion => lesion.MediaId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_condition_lesions_media_assets_media_id");

        modelBuilder.Entity<ScanVerification>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(verification => verification.UserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_scan_verifications_users_user_id");
    }

    private static void ConfigurePlantInventoryChangeReports(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(report => new { report.FarmId, report.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_farms_same_tenant");

        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.ReportedByUserId),
            "fk_plant_inventory_change_reports_users_reported_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.ReviewStartedBy),
            "fk_plant_inventory_change_reports_users_review_started_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.EvidenceRequestedBy),
            "fk_plant_inventory_change_reports_users_evidence_requested_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.VerifiedBy),
            "fk_plant_inventory_change_reports_users_verified_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.RejectedBy),
            "fk_plant_inventory_change_reports_users_rejected_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.WithdrawnBy),
            "fk_plant_inventory_change_reports_users_withdrawn_by");
        ConfigurePlantInventoryChangeActor(
            modelBuilder,
            nameof(PlantInventoryChangeReport.AppliedBy),
            "fk_plant_inventory_change_reports_users_applied_by");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(report => new
            {
                report.EvidenceSurveyOrderId,
                report.TenantId,
                report.FarmId
            })
            .HasPrincipalKey(order => new { order.Id, order.TenantId, order.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_evidence_order_same_tenant_farm");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(report => new { report.EvidenceMissionId, report.FarmId })
            .HasPrincipalKey(mission => new { mission.Id, mission.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_evidence_mission_same_farm");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(report => new
            {
                report.EvidenceFarmBoundaryVersionId,
                report.TenantId,
                report.FarmId
            })
            .HasPrincipalKey(boundary => new { boundary.Id, boundary.TenantId, boundary.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_evidence_boundary_same_tenant_farm");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(report => new
            {
                report.EvidenceFarmBaseMapVersionId,
                report.TenantId,
                report.FarmId
            })
            .HasPrincipalKey(map => new { map.Id, map.TenantId, map.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_evidence_map_same_tenant_farm");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(report => new
            {
                report.AppliedFarmBoundaryVersionId,
                report.TenantId,
                report.FarmId
            })
            .HasPrincipalKey(boundary => new { boundary.Id, boundary.TenantId, boundary.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_applied_boundary_same_tenant_farm");

        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(report => new
            {
                report.AppliedFarmBaseMapVersionId,
                report.TenantId,
                report.FarmId
            })
            .HasPrincipalKey(map => new { map.Id, map.TenantId, map.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_inventory_change_reports_applied_map_same_tenant_farm");
    }

    private static void ConfigurePlantInventoryChangeActor(
        ModelBuilder modelBuilder,
        string foreignKeyProperty,
        string constraintName)
    {
        modelBuilder.Entity<PlantInventoryChangeReport>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(foreignKeyProperty)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName(constraintName);
    }

    private static void ConfigureNotificationsAndAudit(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_notifications_users_user_id");

        modelBuilder.Entity<Notification>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(notification => notification.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_notifications_tenants_tenant_id");

        modelBuilder.Entity<Notification>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(notification => new { notification.FarmId, notification.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_notifications_farms_same_tenant");

        modelBuilder.Entity<AuditLog>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(auditLog => auditLog.UserId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_audit_logs_users_user_id");

        modelBuilder.Entity<AuditLog>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(auditLog => new { auditLog.FarmId, auditLog.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_audit_logs_farms_same_tenant");

        modelBuilder.Entity<AuditLog>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(auditLog => auditLog.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_audit_logs_tenants_tenant_id");

        modelBuilder.Entity<AuditLog>()
            .HasOne<AiProcessingJob>()
            .WithMany()
            .HasForeignKey(auditLog => auditLog.SourceJobId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("fk_audit_logs_ai_jobs_source_job_id");
    }

    private static void ConfigureDiseaseZones(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DiseaseZone>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(zone => new { zone.FarmId, zone.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_farms_same_tenant");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(zone => new
            {
                zone.SurveyOrderId,
                zone.TenantId,
                zone.FarmId
            })
            .HasPrincipalKey(order => new
            {
                order.Id,
                order.TenantId,
                order.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_orders_same_tenant_farm");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<SurveyResult>()
            .WithMany()
            .HasForeignKey(zone => new
            {
                zone.SurveyResultId,
                zone.SurveyOrderId,
                zone.FarmId
            })
            .HasPrincipalKey(result => new
            {
                result.Id,
                result.SurveyOrderId,
                result.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_results_same_order_farm");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(zone => new
            {
                zone.FarmBoundaryVersionId,
                zone.TenantId,
                zone.FarmId
            })
            .HasPrincipalKey(boundary => new
            {
                boundary.Id,
                boundary.TenantId,
                boundary.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_boundaries_same_tenant_farm");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(zone => new
            {
                zone.FarmBaseMapVersionId,
                zone.TenantId,
                zone.FarmId
            })
            .HasPrincipalKey(map => new
            {
                map.Id,
                map.TenantId,
                map.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_base_maps_same_tenant_farm");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<AiProcessingJob>()
            .WithMany()
            .HasForeignKey(zone => zone.SourceJobId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_ai_jobs_source_job_id");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(zone => zone.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_users_reviewed_by");

        modelBuilder.Entity<DiseaseZone>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(zone => zone.PublishedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_disease_zones_users_published_by");

        modelBuilder.Entity<TreatmentRecommendation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(recommendation => recommendation.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_treatment_recommendations_users_created_by");

        modelBuilder.Entity<TreatmentRecommendation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(recommendation => recommendation.PublishedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_treatment_recommendations_users_published_by");

        modelBuilder.Entity<TreatmentRecommendation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(recommendation => recommendation.RetiredBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_treatment_recommendations_users_retired_by");
    }

    private static void ConfigureSurveys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FarmBoundary>()
            .HasOne<SurveyRequest>()
            .WithMany()
            .HasForeignKey(boundary => boundary.SourceSurveyRequestId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_boundaries_requests_source_request_id");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(order => new
            {
                order.FarmBoundaryVersionId,
                order.TenantId,
                order.FarmId
            })
            .HasPrincipalKey(boundary => new
            {
                boundary.Id,
                boundary.TenantId,
                boundary.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_farm_boundary_same_tenant_farm");

        modelBuilder.Entity<SurveyOrderZoneScope>()
            .HasOne<FarmZone>()
            .WithMany()
            .HasForeignKey(scope => new { scope.ZoneId, scope.FarmId })
            .HasPrincipalKey(zone => new { zone.Id, zone.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_zone_scopes_zone_same_farm");

        modelBuilder.Entity<BoundaryException>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(boundaryException => new
            {
                boundaryException.SurveyOrderId,
                boundaryException.TenantId,
                boundaryException.FarmId
            })
            .HasPrincipalKey(order => new
            {
                order.Id,
                order.TenantId,
                order.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_boundary_exceptions_orders_same_tenant_farm");

        modelBuilder.Entity<BoundaryException>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(boundaryException => new
            {
                boundaryException.MissionId,
                boundaryException.FarmId
            })
            .HasPrincipalKey(mission => new
            {
                mission.Id,
                mission.FarmId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_boundary_exceptions_missions_same_farm");

        modelBuilder.Entity<SurveyServicePrice>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(price => price.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_service_prices_users_created_by");

        modelBuilder.Entity<SurveyRequest>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(request => request.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_requests_tenants_tenant_id");

        modelBuilder.Entity<SurveyRequest>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(request => new { request.FarmId, request.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_requests_farms_same_tenant");

        modelBuilder.Entity<SurveyRequest>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(request => request.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_requests_users_requested_by");

        modelBuilder.Entity<SurveyRequestReview>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(review => review.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_request_reviews_users_reviewed_by");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(order => order.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_tenants_tenant_id");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(order => new { order.FarmId, order.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_farms_same_tenant");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(order => order.ScopeConfirmedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_users_scope_confirmed_by");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(order => order.PoleCountConfirmedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_users_pole_count_confirmed_by");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(order => order.PricingConfirmedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_users_pricing_confirmed_by");

        modelBuilder.Entity<DroneMission>()
            .HasOne<CaptureAttempt>()
            .WithOne()
            .HasForeignKey<DroneMission>(mission => new
            {
                mission.CaptureAttemptId,
                mission.TenantId,
                mission.FarmId,
                mission.SurveyOrderId
            })
            .HasPrincipalKey<CaptureAttempt>(attempt => new
            {
                attempt.Id,
                attempt.TenantId,
                attempt.FarmId,
                attempt.OrderId
            })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_drone_missions_capture_attempt_same_owner");

        modelBuilder.Entity<CaptureAttempt>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(attempt => attempt.ReflightApprovedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_attempts_users_reflight_approved_by");

        modelBuilder.Entity<CaptureAttemptHistory>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(history => history.ActorId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_attempt_history_users_actor");

        modelBuilder.Entity<CaptureInputManifest>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(manifest => manifest.MissionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_input_manifests_mission");

        modelBuilder.Entity<CaptureInputApproval>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(approval => approval.MissionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_input_approvals_mission");

        modelBuilder.Entity<CaptureInputApproval>()
            .HasOne<AiProcessingJob>()
            .WithMany()
            .HasForeignKey(approval => approval.ProcessingJobId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_input_approvals_processing_job");

        modelBuilder.Entity<CaptureInputApproval>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(approval => approval.ApprovedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_input_approvals_users_approved_by");

        modelBuilder.Entity<SurveyCancellationDecision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(decision => decision.RequesterId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_cancellation_decisions_users_requester");

        modelBuilder.Entity<SurveyCancellationDecision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(decision => decision.DecisionActorId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_cancellation_decisions_users_actor");


        modelBuilder.Entity<SurveyOrder>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(order => new { order.FarmBaseMapVersionId, order.FarmId })
            .HasPrincipalKey(map => new { map.Id, map.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_farm_base_map_same_farm");

        modelBuilder.Entity<SurveyAppointment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(appointment => appointment.ConfirmedBySystemManagerId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_appointments_users_confirmed_by_manager");

        modelBuilder.Entity<SurveyAppointment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(appointment => appointment.ConfirmedByTenantOwnerId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_appointments_users_confirmed_by");

        modelBuilder.Entity<SurveyAppointment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(appointment => appointment.ProposedBySystemManagerId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_appointments_users_proposed_by");

        modelBuilder.Entity<SurveyResult>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(result => result.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_results_users_reviewed_by");

        modelBuilder.Entity<SurveyResult>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(result => result.PublishedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_results_users_published_by");

        modelBuilder.Entity<FarmBaseMapVersion>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(map => new { map.SourceSurveyOrderId, map.TenantId, map.FarmId })
            .HasPrincipalKey(order => new { order.Id, order.TenantId, order.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_base_map_versions_orders_same_tenant_farm");

        modelBuilder.Entity<FarmBaseMapVersion>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(map => map.PublishedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_farm_base_map_versions_users_published_by");

        modelBuilder.Entity<DroneMission>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(mission => new { mission.SurveyOrderId, mission.TenantId, mission.FarmId })
            .HasPrincipalKey(order => new { order.Id, order.TenantId, order.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_drone_missions_orders_same_tenant_farm");

        modelBuilder.Entity<PreflightChecklistDefinition>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(definition => definition.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_preflight_definitions_users_created_by");

        modelBuilder.Entity<MissionPreflightChecklist>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(checklist => checklist.CompletedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mission_preflight_checklists_users_completed_by");

        modelBuilder.Entity<MissionPlantObservation>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(observation => new { observation.FarmBaseMapVersionId, observation.FarmId })
            .HasPrincipalKey(map => new { map.Id, map.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_observations_farm_base_map_same_farm");

        modelBuilder.Entity<PlantScan>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(scan => new { scan.SurveyOrderId, scan.FarmId })
            .HasPrincipalKey(order => new { order.Id, order.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_scans_orders_same_farm");

        modelBuilder.Entity<PlantScan>()
            .HasOne<SurveyResult>()
            .WithMany()
            .HasForeignKey(scan => new { scan.SurveyResultId, scan.SurveyOrderId, scan.FarmId })
            .HasPrincipalKey(result => new { result.Id, result.SurveyOrderId, result.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_scans_results_same_order_farm");

        modelBuilder.Entity<SurveyOrder>()
            .HasOne<SurveyOrderPoleCountSnapshot>()
            .WithMany()
            .HasForeignKey(order => order.VerifiedPoleCountSnapshotId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_orders_pole_count_snapshot");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshot>()
            .HasOne<SurveyOrder>()
            .WithMany()
            .HasForeignKey(s => new { s.SurveyOrderId, s.TenantId, s.FarmId })
            .HasPrincipalKey(o => new { o.Id, o.TenantId, o.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshots_order");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshot>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(s => new { s.FarmBaseMapVersionId, s.TenantId, s.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshots_base_map");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshot>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(s => new { s.FarmBoundaryVersionId, s.TenantId, s.FarmId })
            .HasPrincipalKey(b => new { b.Id, b.TenantId, b.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshots_boundary");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshot>()
            .HasOne<SpatialPolicy>()
            .WithMany()
            .HasForeignKey(s => s.SpatialPolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshots_spatial_policy");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshotItem>()
            .HasOne<MappingCandidateBatch>()
            .WithMany()
            .HasForeignKey(i => new { i.MappingCandidateBatchId, i.TenantId, i.FarmId })
            .HasPrincipalKey(b => new { b.Id, b.TenantId, b.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshot_items_batch");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshotItem>()
            .HasOne<MappingCandidate>()
            .WithMany()
            .HasForeignKey(i => new { i.MappingCandidateId, i.MappingCandidateBatchId })
            .HasPrincipalKey(c => new { c.Id, c.BatchId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshot_items_candidate");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshotItem>()
            .HasOne<PlantProfile>()
            .WithMany()
            .HasForeignKey(i => new { i.PlantProfileId, i.TenantId, i.FarmId })
            .HasPrincipalKey(p => new { p.Id, p.TenantId, p.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshot_items_profile");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshotItem>()
            .HasOne<PlantProfile>()
            .WithMany()
            .HasForeignKey(i => new { i.TargetPlantProfileId, i.TenantId, i.FarmId })
            .HasPrincipalKey(p => new { p.Id, p.TenantId, p.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshot_items_target_profile");

        modelBuilder.Entity<SurveyOrderPoleCountSnapshot>()
            .HasOne<MappingCandidateBatch>()
            .WithMany()
            .HasForeignKey(s => new { s.MappingCandidateBatchId, s.TenantId, s.FarmId })
            .HasPrincipalKey(b => new { b.Id, b.TenantId, b.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_order_pole_count_snapshots_batch_same_tenant_farm");

        modelBuilder.Entity<PlantProfileObservation>()
            .HasOne<MappingCandidate>()
            .WithMany()
            .HasForeignKey(o => new { o.CandidateId, o.MappingCandidateBatchId })
            .HasPrincipalKey(c => new { c.Id, c.BatchId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_plant_profile_observations_candidate");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<CaptureAttempt>()
            .WithMany()
            .HasForeignKey(r => new { r.CaptureAttemptId, r.TenantId, r.FarmId, r.SurveyOrderId })
            .HasPrincipalKey(a => new { a.Id, a.TenantId, a.FarmId, a.OrderId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_attempt");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(r => new { r.MissionId, r.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_mission");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<MappingCandidateBatch>()
            .WithMany()
            .HasForeignKey(r => new { r.MappingCandidateBatchId, r.TenantId, r.FarmId })
            .HasPrincipalKey(b => new { b.Id, b.TenantId, b.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_batch");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(r => new { r.FarmBaseMapVersionId, r.TenantId, r.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_base_map");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(r => new { r.BaselineMapVersionId, r.TenantId, r.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_baseline_map");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(r => new { r.FarmBoundaryVersionId, r.TenantId, r.FarmId })
            .HasPrincipalKey(b => new { b.Id, b.TenantId, b.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_boundary");

        modelBuilder.Entity<SurveyInternalApprovedResultRevision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_internal_approved_result_revisions_reviewer");

        modelBuilder.Entity<SurveyInvoiceRevision>()
            .HasOne<SurveyServicePrice>()
            .WithMany()
            .HasForeignKey(i => i.SurveyServicePriceId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_invoice_revisions_service_price");

        modelBuilder.Entity<SurveyInvoiceRevision>()
            .HasOne<BusinessPolicyVersion>()
            .WithMany()
            .HasForeignKey(i => i.CommercialPolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_invoice_revisions_policy_version");

        modelBuilder.Entity<SurveyInvoiceRevision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(i => i.FinalizedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_invoice_revisions_users_finalized_by");

        modelBuilder.Entity<SurveyInvoiceRevision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(i => i.ZeroPoleApprovedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_invoice_revisions_users_zero_pole_approved_by");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<CaptureAttempt>()
            .WithMany()
            .HasForeignKey(b => new { b.CaptureAttemptId, b.TenantId, b.FarmId, b.SurveyOrderId })
            .HasPrincipalKey(a => new { a.Id, a.TenantId, a.FarmId, a.OrderId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_attempt");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<DroneMission>()
            .WithMany()
            .HasForeignKey(b => new { b.MissionId, b.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_mission");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<MappingCandidateBatch>()
            .WithMany()
            .HasForeignKey(b => new { b.MappingCandidateBatchId, b.TenantId, b.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_mapping_batch");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(b => new { b.FarmBaseMapVersionId, b.TenantId, b.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_base_map");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<FarmBaseMapVersion>()
            .WithMany()
            .HasForeignKey(b => new { b.BaselineMapVersionId, b.TenantId, b.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_baseline_map");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<FarmBoundary>()
            .WithMany()
            .HasForeignKey(b => new { b.FarmBoundaryVersionId, b.TenantId, b.FarmId })
            .HasPrincipalKey(m => new { m.Id, m.TenantId, m.FarmId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_boundary");

        modelBuilder.Entity<SurveyComboImportBatch>()
            .HasOne<BusinessPolicyVersion>()
            .WithMany()
            .HasForeignKey(b => b.BusinessPolicyVersionId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_import_batches_policy_version");

        modelBuilder.Entity<SurveyComboReviewRevision>()
            .HasOne<CaptureAttempt>()
            .WithMany()
            .HasForeignKey(r => new { r.CaptureAttemptId, r.TenantId, r.FarmId, r.SurveyOrderId })
            .HasPrincipalKey(a => new { a.Id, a.TenantId, a.FarmId, a.OrderId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_review_revisions_attempt");

        modelBuilder.Entity<SurveyComboReviewRevision>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.ReviewedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_combo_review_revisions_reviewer");

        modelBuilder.Entity<SurveyResultReviewOperation>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(o => o.ActorId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_result_review_operations_actor");

        modelBuilder.Entity<SurveyPayment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.InvalidatedBy)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_survey_payments_invalidated_by");

        modelBuilder.Entity<SurveyOrderManagerAssignment>()
            .HasOne<SystemManagerProfile>()
            .WithMany()
            .HasForeignKey(assignment => assignment.SystemManagerProfileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_manager_profile");

        modelBuilder.Entity<SurveyOrderManagerAssignment>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(assignment => assignment.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_tenant");

        modelBuilder.Entity<SurveyOrderManagerAssignment>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(assignment => new { assignment.FarmId, assignment.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_farm");

        modelBuilder.Entity<SurveyOrderManagerAssignment>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(assignment => assignment.AssignedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_order_mgr_assignments_assigned_by");

        modelBuilder.Entity<ManagerFlightDeadlinePolicy>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(policy => policy.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_policies_created_by");

        modelBuilder.Entity<ManagerFlightDeadlineOverrun>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(overrun => overrun.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_tenant");

        modelBuilder.Entity<ManagerFlightDeadlineOverrun>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(overrun => new { overrun.FarmId, overrun.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_farm");

        modelBuilder.Entity<ManagerFlightDeadlineOverrun>()
            .HasOne<SystemManagerProfile>()
            .WithMany()
            .HasForeignKey(overrun => overrun.SystemManagerProfileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_manager_profile");

        modelBuilder.Entity<ManagerFlightDeadlineOverrun>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(overrun => overrun.SubmittedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_submitted_by");

        modelBuilder.Entity<ManagerFlightDeadlineOverrun>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(overrun => overrun.ReviewedBy)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_mgr_deadline_overruns_reviewed_by");

        modelBuilder.Entity<FieldCheckinPolicy>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(policy => policy.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_policies_created_by");

        modelBuilder.Entity<CaptureFieldCheckinChallenge>()
            .HasOne<SystemManagerProfile>()
            .WithMany()
            .HasForeignKey(challenge => challenge.SystemManagerProfileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_field_checkin_challenges_manager_profile");

        modelBuilder.Entity<CaptureFieldEvidence>()
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(evidence => evidence.TenantId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_tenant");

        modelBuilder.Entity<CaptureFieldEvidence>()
            .HasOne<Farm>()
            .WithMany()
            .HasForeignKey(evidence => new { evidence.FarmId, evidence.TenantId })
            .HasPrincipalKey(farm => new { farm.Id, farm.TenantId })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_farm");

        modelBuilder.Entity<CaptureFieldEvidence>()
            .HasOne<SystemManagerProfile>()
            .WithMany()
            .HasForeignKey(evidence => evidence.SystemManagerProfileId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_manager_profile");

        modelBuilder.Entity<CaptureFieldEvidence>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(evidence => evidence.SubmittedBy)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_capture_field_evidences_submitted_by");
    }
}
