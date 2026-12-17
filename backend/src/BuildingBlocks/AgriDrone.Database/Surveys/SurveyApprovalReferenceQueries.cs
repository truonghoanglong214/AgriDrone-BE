using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Abstractions.Requests;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SurveyApprovalReferenceQueries(
    SurveyApprovalDbContext context,
    V3FollowUpBaselineEligibilityReader baselineEligibilityReader)
    : ISurveyApprovalReferenceQueries
{
    private sealed record BookingPriceRow(Guid Id, decimal PricePerPole, decimal? MappingPricePerPole, decimal? PlantHealthPricePerPole);

    public async Task<SurveyApprovalServiceReference?>
        GetServiceForApprovalAsync(
            Guid surveyServiceId,
            CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT id
            FROM survey.survey_services
            WHERE id = @service_id
            FOR SHARE
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("service_id", surveyServiceId));

        if (!exists)
        {
            return null;
        }

        var service = await context.SurveyServices
            .AsNoTracking()
            .SingleAsync(service => service.Id == surveyServiceId, cancellationToken);

        // V3 resolves price and policy versions through the commercial snapshot resolver.
        // Legacy booking freezes its own effective per-pole rate in the same transaction.
        BookingPriceRow? price = null;
        if (service.Scope == ContractScope.Legacy)
        {
            var prices = await context.Database.SqlQuery<BookingPriceRow>($"""
                SELECT id AS "Id", price_per_pole AS "PricePerPole",
                    mapping_price_per_pole AS "MappingPricePerPole", plant_health_price_per_pole AS "PlantHealthPricePerPole"
                FROM survey.survey_service_prices
                WHERE survey_service_id = {surveyServiceId}
                  AND price_per_pole IS NOT NULL AND price_per_ha IS NULL
                  AND btrim(currency) = 'VND'
                  AND effective_from <= now()
                  AND (effective_to IS NULL OR effective_to > now())
                FOR SHARE
                """).ToListAsync(cancellationToken);
            if (prices.Count != 1) return null;
            price = prices[0];
        }

        return new SurveyApprovalServiceReference(
            service.Id,
            service.ServiceType,
            service.Status,
            service.Version,
            service.Scope,
            PriceId: price?.Id,
            PricePerPole: price?.PricePerPole,
            MappingPricePerPole: price?.MappingPricePerPole,
            PlantHealthPricePerPole: price?.PlantHealthPricePerPole);
    }

    public async Task<SurveyApprovalTenantOwnerReference?>
        GetTenantOwnerForApprovalAsync(
            Guid tenantId,
            Guid userId,
            CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT membership.id
            FROM identity.tenant_memberships AS membership
            JOIN identity.tenants AS tenant
              ON tenant.id = membership.tenant_id
            JOIN identity.users AS app_user
              ON app_user.id = membership.user_id
            WHERE membership.tenant_id = @tenant_id
              AND membership.user_id = @user_id
            FOR SHARE OF membership, tenant, app_user
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("tenant_id", tenantId),
            SurveyApprovalRowLock.Id("user_id", userId));

        if (!exists)
        {
            return null;
        }

        var membership = await context.TenantMemberships
            .AsNoTracking()
            .SingleAsync(
                item => item.TenantId == tenantId && item.UserId == userId,
                cancellationToken);
        var tenant = await context.Tenants
            .AsNoTracking()
            .SingleAsync(item => item.Id == tenantId, cancellationToken);
        var user = await context.Users
            .AsNoTracking()
            .SingleAsync(item => item.Id == userId, cancellationToken);

        return new SurveyApprovalTenantOwnerReference(
            tenantId,
            userId,
            membership.Role == TenantMemberRole.Owner,
            membership.Status == GeneralStatus.Active,
            tenant.Status == GeneralStatus.Active,
            user.Status == UserStatus.Active,
            membership.Version);
    }

    public async Task<SurveyApprovalFarmReference?> GetFarmForApprovalAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT id
            FROM farm.farms
            WHERE id = @farm_id AND tenant_id = @tenant_id
            FOR SHARE
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("farm_id", farmId),
            SurveyApprovalRowLock.Id("tenant_id", tenantId));

        if (!exists)
        {
            return null;
        }

        var farm = await context.Farms
            .AsNoTracking()
            .SingleAsync(
                item => item.Id == farmId && item.TenantId == tenantId,
                cancellationToken);

        return new SurveyApprovalFarmReference(
            tenantId,
            farmId,
            farm.Status == GeneralStatus.Active && !farm.IsArchived,
            farm.Version);
    }

    public async Task<SurveyApprovalManagerReference?> GetManagerForApprovalAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT profile.id
            FROM identity.system_manager_profiles AS profile
            JOIN identity.users AS app_user ON app_user.id = profile.user_id
            WHERE profile.id = @profile_id
            FOR UPDATE OF profile
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("profile_id", systemManagerProfileId));

        if (!exists)
        {
            return null;
        }

        var profile = await context.SystemManagerProfiles
            .AsNoTracking()
            .SingleAsync(
                item => item.Id == systemManagerProfileId,
                cancellationToken);
        var user = await context.Users
            .AsNoTracking()
            .SingleAsync(item => item.Id == profile.UserId, cancellationToken);
        var hasActiveOrderAssignment = await context.SurveyOrderManagerAssignments
            .AsNoTracking()
            .AnyAsync(
                item => item.SystemManagerProfileId == systemManagerProfileId &&
                        (item.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                         item.Status == SurveyOrderManagerAssignmentStatus.Accepted),
                cancellationToken);

        return new SurveyApprovalManagerReference(
            profile.Id,
            profile.UserId,
            user.Status == UserStatus.Active,
            profile.Status == SystemManagerProfileStatus.Active,
            profile.Availability == SystemManagerAvailabilityStatus.Available && !hasActiveOrderAssignment,
            profile.Version);
    }

    public async Task<SurveyApprovalPrimaryAssignmentReference?>
        GetActivePrimaryAssignmentForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT id
            FROM identity.farm_manager_assignments
            WHERE tenant_id = @tenant_id
              AND farm_id = @farm_id
              AND ended_at IS NULL
            FOR SHARE
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("tenant_id", tenantId),
            SurveyApprovalRowLock.Id("farm_id", farmId));

        if (!exists)
        {
            return null;
        }

        var assignment = await context.FarmManagerAssignments
            .AsNoTracking()
            .SingleAsync(
                item => item.TenantId == tenantId &&
                        item.FarmId == farmId &&
                        item.EndedAt == null,
                cancellationToken);

        return new SurveyApprovalPrimaryAssignmentReference(
            assignment.Id,
            assignment.TenantId,
            assignment.FarmId,
            assignment.SystemManagerProfileId,
            assignment.Version);
    }

    public async Task<SurveyApprovalFarmBaselineReference>
        GetFarmBaselineForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT base_map.id
            FROM farm.farm_base_map_versions AS base_map
            JOIN survey.survey_orders AS source_order
              ON source_order.id = base_map.source_survey_order_id
             AND source_order.tenant_id = base_map.tenant_id
             AND source_order.farm_id = base_map.farm_id
            WHERE base_map.tenant_id = @tenant_id
              AND base_map.farm_id = @farm_id
              AND base_map.status = 'PUBLISHED'::system.farm_base_map_status
            FOR SHARE OF base_map, source_order
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("tenant_id", tenantId),
            SurveyApprovalRowLock.Id("farm_id", farmId));

        if (!exists)
        {
            return new SurveyApprovalFarmBaselineReference(
                tenantId,
                farmId,
                CurrentPublishedBaseMapVersionId: null,
                ConfirmedActivePoleCount: null);
        }

        var baseMap = await context.FarmBaseMapVersions
            .AsNoTracking()
            .SingleAsync(
                map => map.TenantId == tenantId &&
                       map.FarmId == farmId &&
                       map.Status == FarmBaseMapStatus.Published,
                cancellationToken);
        var sourceOrder = await context.SurveyOrders
            .AsNoTracking()
            .SingleAsync(
                order => order.Id == baseMap.SourceSurveyOrderId,
                cancellationToken);

        return new SurveyApprovalFarmBaselineReference(
            tenantId,
            farmId,
            baseMap.Id,
            sourceOrder.ConfirmedSurveyPoleCount?.Value);
    }

    public async Task<SurveyApprovalFarmBaselineReference>
        GetV3FollowUpBaselineForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            CancellationToken cancellationToken = default)
    {
        var eligibility = await baselineEligibilityReader.GetEligibleAsync(
            context, tenantId, farmId, cancellationToken);

        return new SurveyApprovalFarmBaselineReference(
            tenantId,
            farmId,
            eligibility.IsEligible ? eligibility.BaseMapVersionId : null,
            eligibility.IsEligible ? eligibility.ConfirmedActivePoleCount : null,
            eligibility.IsEligible ? eligibility.BaselineMapVersionId : null,
            eligibility.IsEligible ? eligibility.FarmBoundaryVersionId : null);
    }

    public async Task<SurveyApprovalPreviousOrderReference?>
        GetPreviousOrderCandidateForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            Guid surveyServiceId,
            CancellationToken cancellationToken = default)
    {
        var exists = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT survey_order.id
            FROM survey.survey_orders AS survey_order
            JOIN survey.survey_results AS survey_result
              ON survey_result.survey_order_id = survey_order.id
             AND survey_result.tenant_id = survey_order.tenant_id
             AND survey_result.farm_id = survey_order.farm_id
            WHERE survey_order.tenant_id = @tenant_id
              AND survey_order.farm_id = @farm_id
              AND survey_order.survey_service_id = @service_id
              AND survey_order.status = 'COMPLETED'::system.survey_order_status
              AND survey_result.status = 'PUBLISHED'::system.survey_result_status
              AND survey_result.invalidated_at IS NULL
            ORDER BY survey_result.published_at DESC, survey_order.id DESC
            LIMIT 1
            FOR SHARE OF survey_order, survey_result
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("tenant_id", tenantId),
            SurveyApprovalRowLock.Id("farm_id", farmId),
            SurveyApprovalRowLock.Id("service_id", surveyServiceId));

        if (!exists)
        {
            return null;
        }

        var previous = await (
                from order in context.SurveyOrders.AsNoTracking()
                join result in context.SurveyResults.AsNoTracking()
                    on new { order.Id, order.TenantId, order.FarmId }
                    equals new
                    {
                        Id = result.SurveyOrderId,
                        result.TenantId,
                        result.FarmId
                    }
                where order.TenantId == tenantId &&
                      order.FarmId == farmId &&
                      order.SurveyServiceId == surveyServiceId &&
                      order.Status == SurveyOrderStatus.Completed &&
                      result.Status == SurveyResultStatus.Published &&
                      result.InvalidatedAt == null
                orderby result.PublishedAt descending, order.Id descending
                select new
                {
                    OrderId = order.Id,
                    order.FarmBaseMapVersionId,
                    result.PublishedAt,
                    result.Provenance
                })
            .FirstAsync(cancellationToken);

        return new SurveyApprovalPreviousOrderReference(
            previous.OrderId,
            previous.PublishedAt!.Value,
            previous.FarmBaseMapVersionId,
            ReadProvenanceValue(
                previous.Provenance.RootElement,
                "labelDatasetVersion",
                "datasetVersion"),
            ReadProvenanceValue(
                previous.Provenance.RootElement,
                "annotationRuleVersion"));
    }

    public async Task<NewCustomerEmailCheckResult> CheckNewCustomerEmailConflictForApprovalAsync(
        string applicantEmail,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicantEmail);
        DomainGuard.Utc(evaluatedAt);
        var email = applicantEmail.Trim().ToLowerInvariant();

        var hasActiveOwnerLock = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT membership.id
            FROM identity.tenant_memberships AS membership
            JOIN identity.users AS app_user
              ON app_user.id = membership.user_id
            JOIN identity.tenants AS tenant
              ON tenant.id = membership.tenant_id
            WHERE app_user.email = @email::citext
              AND app_user.status = 'ACTIVE'::system.user_status
              AND app_user.deleted_at IS NULL
              AND tenant.status = 'ACTIVE'::system.general_status
              AND tenant.deleted_at IS NULL
              AND membership.role = 'OWNER'::system.tenant_member_role
              AND membership.status = 'ACTIVE'::system.general_status
            ORDER BY tenant.id, app_user.id, membership.id
            FOR SHARE OF tenant, app_user, membership
            """,
            cancellationToken,
            SurveyApprovalRowLock.String("email", email));

        var hasActiveOwner = hasActiveOwnerLock && await (
            from membership in context.TenantMemberships.AsNoTracking()
            join user in context.Users.AsNoTracking() on membership.UserId equals user.Id
            join tenant in context.Tenants.AsNoTracking() on membership.TenantId equals tenant.Id
            where user.Email == email
                  && user.Status == UserStatus.Active
                  && user.DeletedAt == null
                  && tenant.Status == GeneralStatus.Active
                  && tenant.DeletedAt == null
                  && membership.Role == TenantMemberRole.Owner
                  && membership.Status == GeneralStatus.Active
            select membership.Id)
            .AnyAsync(cancellationToken);

        var hasPendingInvitationLock = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT invitation.id
            FROM identity.tenant_invitations AS invitation
            JOIN identity.tenants AS tenant
              ON tenant.id = invitation.tenant_id
            WHERE invitation.email = @email::citext
              AND invitation.role = 'OWNER'::system.tenant_member_role
              AND invitation.status = 'PENDING'::system.tenant_invitation_status
              AND invitation.expires_at > @evaluated_at
              AND tenant.status = 'ACTIVE'::system.general_status
              AND tenant.deleted_at IS NULL
            ORDER BY tenant.id, invitation.id
            FOR SHARE OF tenant, invitation
            """,
            cancellationToken,
            SurveyApprovalRowLock.String("email", email),
            SurveyApprovalRowLock.Timestamp("evaluated_at", evaluatedAt));

        var hasPendingInvitation = hasPendingInvitationLock && await (
            from invitation in context.TenantInvitations.AsNoTracking()
            join tenant in context.Tenants.AsNoTracking() on invitation.TenantId equals tenant.Id
            where invitation.Email == email
                  && invitation.Role == TenantMemberRole.Owner
                  && invitation.Status == TenantInvitationStatus.Pending
                  && invitation.ExpiresAt > evaluatedAt
                  && tenant.Status == GeneralStatus.Active
                  && tenant.DeletedAt == null
            select invitation.Id)
            .AnyAsync(cancellationToken);

        return new NewCustomerEmailCheckResult(hasActiveOwner, hasPendingInvitation);
    }

    public async Task<SurveyApprovalFlightDeadlinePolicyReference?>
        GetActiveManagerFlightDeadlinePolicyForApprovalAsync(
            CancellationToken cancellationToken = default)
    {
        return await context.Database.SqlQuery<SurveyApprovalFlightDeadlinePolicyReference>($"""
            SELECT id AS "PolicyId",
                   version_number AS "VersionNumber",
                   default_deadline_days AS "DefaultDeadlineDays",
                   min_allowed_deadline_days AS "MinAllowedDeadlineDays",
                   max_allowed_deadline_days AS "MaxAllowedDeadlineDays",
                   allow_per_order_override AS "AllowPerOrderOverride",
                   time_zone_id AS "TimeZoneId"
            FROM survey.manager_flight_deadline_policies
            WHERE effective_to IS NULL
            ORDER BY version_number DESC
            LIMIT 1
            FOR SHARE
            """)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static string? ReadProvenanceValue(
        System.Text.Json.JsonElement root,
        params string[] propertyNames)
    {
        if (TryReadString(root, propertyNames, out var value))
        {
            return value;
        }

        return root.TryGetProperty("plantHealthSemantics", out var semantics) &&
               semantics.ValueKind == System.Text.Json.JsonValueKind.Object &&
               TryReadString(semantics, propertyNames, out value)
            ? value
            : null;
    }

    private static bool TryReadString(
        System.Text.Json.JsonElement element,
        IReadOnlyList<string> propertyNames,
        out string? value)
    {
        foreach (var propertyName in propertyNames)
        {
            if (element.TryGetProperty(propertyName, out var property) &&
                property.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                value = property.GetString()?.Trim();
                return !string.IsNullOrWhiteSpace(value);
            }
        }

        value = null;
        return false;
    }
}
