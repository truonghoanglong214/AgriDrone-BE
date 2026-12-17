using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AgriDrone.Database;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.Modules.Missions.Domain.Telemetry;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Plants.Domain.Conditions;
using AgriDrone.Modules.Plants.Domain.Plants;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Authentication;
using AgriDrone.SharedInfrastructure.Messaging.Consumers;
using AgriDrone.SharedInfrastructure.Messaging.Persistence;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Domain.Spatial;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// Shared base class for HTTP API integration tests using <see cref="AgriDroneApiWebFactory"/>.
/// Provides role-authenticated <see cref="HttpClient"/> factories, JSON helpers, and PostgreSQL state seeders.
/// </summary>
public abstract class ApiHttpTestBase(AgriDroneApiWebFactory factory)
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected AgriDroneApiWebFactory Factory { get; } = factory;

    protected HttpClient CreateAnonymousClient() => Factory.CreateClient();

    protected HttpClient CreateAdminClient(Guid adminUserId) =>
        CreateAuthenticatedClient(
            AgriDroneApiWebFactory.CreateAccessToken(
                adminUserId,
                $"admin-{adminUserId:N}@test.local",
                systemRole: SystemRoleCodes.SystemAdmin));

    protected HttpClient CreateManagerClient(Guid managerUserId) =>
        CreateAuthenticatedClient(
            AgriDroneApiWebFactory.CreateAccessToken(
                managerUserId,
                $"mgr-{managerUserId:N}@test.local",
                systemRole: SystemRoleCodes.SystemManager));

    protected HttpClient CreateOwnerClient(Guid ownerUserId, Guid tenantId, Guid membershipId) =>
        CreateAuthenticatedClient(
            AgriDroneApiWebFactory.CreateAccessToken(
                ownerUserId,
                $"owner-{ownerUserId:N}@test.local",
                tenantId: tenantId,
                tenantMembershipId: membershipId,
                tenantRole: "OWNER"));

    private HttpClient CreateAuthenticatedClient(string jwt)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return client;
    }

    protected static Task<HttpResponseMessage> PostJsonAsync(
        HttpClient client,
        string url,
        object? payload = null,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = payload is null
                ? new StringContent("{}", Encoding.UTF8, "application/json")
                : JsonContent.Create(payload, options: JsonOptions)
        };
        if (headers is not null)
        {
            foreach (var (key, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(key, value);
            }
        }

        return client.SendAsync(request);
    }

    protected static Task<HttpResponseMessage> PutJsonAsync(
        HttpClient client,
        string url,
        object? payload = null) =>
        client.PutAsJsonAsync(url, payload ?? new { }, JsonOptions);

    protected static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(raw), $"Expected JSON body for HTTP {(int)response.StatusCode} but got empty response.");
        return JsonDocument.Parse(raw);
    }

    protected async Task<AgriDroneSchemaDbContext> OpenDbContextAsync()
    {
        var builder = new NpgsqlDataSourceBuilder(Factory.ConnectionString);
        PostgreSqlEnumMappings.ConfigureDataSource(builder);
        var dataSource = builder.Build();
        var options = new DbContextOptionsBuilder<AgriDroneSchemaDbContext>();
        AgriDroneSchemaDbContextOptions.Configure(options, dataSource);
        return await Task.FromResult(new AgriDroneSchemaDbContext(options.Options));
    }

    protected async Task ExecuteSqlAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        await cmd.ExecuteNonQueryAsync();
    }

    protected async Task<T> ScalarSqlAsync<T>(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        var result = await cmd.ExecuteScalarAsync();
        if (result is null or DBNull)
        {
            return default!;
        }

        if (typeof(T) == typeof(uint) || typeof(T) == typeof(uint?))
        {
            return (T)(object)Convert.ToUInt32(result, System.Globalization.CultureInfo.InvariantCulture);
        }

        return (T)result;
    }

    protected async Task<uint> GetVersionAsync(string schemaQualifiedTable, Guid id)
    {
        if (string.Equals(schemaQualifiedTable, "survey.capture_attempts", StringComparison.OrdinalIgnoreCase))
        {
            var version = await ScalarSqlAsync<long>(
                "SELECT version FROM survey.capture_attempts WHERE id = @id;",
                ("id", id));
            return checked((uint)version);
        }

        var xidText = await ScalarSqlAsync<string>(
            $"SELECT xmin::text FROM {schemaQualifiedTable} WHERE id = @id;",
            ("id", id));
        return uint.Parse(xidText, System.Globalization.CultureInfo.InvariantCulture);
    }

    protected sealed record ApiGraph(
        Guid TenantId,
        Guid OwnerMembershipId,
        Guid FarmId,
        Guid DroneId,
        Guid OrderId,
        Guid RequestId,
        Guid AppointmentId,
        Guid ManagerUserId,
        Guid ManagerProfileId,
        Guid OwnerUserId,
        Guid AdminUserId,
        Guid ObligationId,
        Guid PolicyVersionId,
        Guid ServiceId,
        Guid ServiceRevisionId,
        Guid PriceVersionId,
        Guid DepositPolicyId,
        Guid ClaimPolicyId,
        Guid CancellationPolicyId,
        DateTimeOffset AppStartAt,
        DateTimeOffset AppEndAt,
        Guid? FarmBaseMapVersionId = null,
        Guid? FarmBoundaryId = null);

    protected async Task<ApiGraph> SeedOrderGraphAsync(
        SurveyOrderStatus initialStatus = SurveyOrderStatus.ReadyForCapture,
        bool isAssignedManager = true,
        bool isSatisfiedDeposit = true,
        bool hasConfirmedAppointment = true,
        string serviceCode = "COMBO",
        bool isFollowUp = false,
        int ownerCancellationCutoffHours = 0,
        DateTimeOffset? proposedCaptureStartAt = null,
        int pricePerPole = 5_000,
        Guid? reuseAdminUserId = null)
    {
        var tenantId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var farmId = Guid.NewGuid();
        var droneId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var appointmentId = Guid.NewGuid();
        var managerUserId = Guid.NewGuid();
        var ownerUserId = Guid.NewGuid();
        var adminUserId = reuseAdminUserId ?? Guid.NewGuid();
        var obligationId = Guid.NewGuid();
        var adminRoleId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var previousRequestId = Guid.NewGuid();
        var previousOrderId = Guid.NewGuid();
        var baselineMapVersionId = Guid.NewGuid();
        var baselineBoundaryId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();

        Guid serviceId;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT id FROM survey.survey_services WHERE code = '{serviceCode}' LIMIT 1;";
            serviceId = (Guid)(await cmd.ExecuteScalarAsync())!;
        }

        Guid policyVersionId = Guid.NewGuid();
        Guid depositPolicyId = Guid.NewGuid();
        Guid claimPolicyId = Guid.NewGuid();
        Guid cancellationPolicyId = Guid.NewGuid();
        string policyFingerprint = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        bool hasBundle = false;

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, survey_deposit_policy_id, claim_policy_id, cancellation_policy_id, policy_fingerprint
                FROM survey.business_policy_versions
                WHERE stream_key = 'DEFAULT'
                ORDER BY version_number ASC
                LIMIT 1;
                """;
            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                hasBundle = true;
                policyVersionId = reader.GetGuid(0);
                depositPolicyId = reader.GetGuid(1);
                claimPolicyId = reader.GetGuid(2);
                cancellationPolicyId = reader.GetGuid(3);
                policyFingerprint = reader.GetString(4);
            }
        }

        var revisionId = await ScalarSqlAsync<Guid?>(
            $"SELECT id FROM survey.survey_service_revisions WHERE survey_service_id = '{serviceId}' ORDER BY version_number ASC LIMIT 1;") ?? Guid.Empty;
        var priceVersionId = await ScalarSqlAsync<Guid?>(
            $"SELECT id FROM survey.survey_service_prices WHERE survey_service_id = '{serviceId}' ORDER BY version_number ASC LIMIT 1;") ?? Guid.Empty;
        var now = DateTimeOffset.UtcNow;
        var seededAt = now.AddMinutes(-10);

        await ExecuteSqlAsync($$"""
            INSERT INTO identity.users (id, email, password_hash, full_name, phone, status)
            VALUES
              ('{{managerUserId}}', 'mgr-{{managerUserId:N}}@test.local', 'hash', 'Manager User', '0901000101', 'ACTIVE'::system.user_status),
              ('{{ownerUserId}}', 'owner-{{ownerUserId:N}}@test.local', 'hash', 'Owner User', '0901000102', 'ACTIVE'::system.user_status),
              ('{{adminUserId}}', 'admin-{{adminUserId:N}}@test.local', 'hash', 'Admin User', '0901000103', 'ACTIVE'::system.user_status)
            ON CONFLICT (id) DO NOTHING;

            INSERT INTO identity.roles (id, code, name)
            VALUES ('{{adminRoleId}}', 'SYSTEM_ADMIN', 'System Administrator')
            ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name;

            INSERT INTO identity.user_roles (user_id, role_id)
            SELECT '{{adminUserId}}', id FROM identity.roles WHERE code = 'SYSTEM_ADMIN'
            ON CONFLICT DO NOTHING;

            INSERT INTO identity.tenants (id, code, name)
            VALUES ('{{tenantId}}', '{{($"TEN-{tenantId:N}")[..15]}}', 'Test Tenant');

            INSERT INTO identity.tenant_memberships (id, tenant_id, user_id, role, status)
            VALUES ('{{membershipId}}', '{{tenantId}}', '{{ownerUserId}}', 'OWNER'::system.tenant_member_role, 'ACTIVE'::system.general_status);

            INSERT INTO farm.farms (id, tenant_id, code, name, address, area_hectares, center_point, created_by)
            VALUES ('{{farmId}}', '{{tenantId}}', '{{($"FRM-{farmId:N}")[..15]}}', 'Test Orchard', 'Binh Thuan Test Addr', 2.5000, ST_SetSRID(ST_MakePoint(106.5, 10.5), 4326), '{{ownerUserId}}');

            INSERT INTO identity.system_manager_profiles (id, user_id, availability, status, created_at, updated_at)
            VALUES ('{{profileId}}', '{{managerUserId}}', 'AVAILABLE'::system.system_manager_availability_status, 'ACTIVE'::system.system_manager_profile_status, '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO identity.farm_manager_assignments (id, tenant_id, farm_id, system_manager_profile_id, assigned_by, assignment_reason, assigned_at, ended_at)
            VALUES ('{{assignmentId}}', '{{tenantId}}', '{{farmId}}', '{{profileId}}', '{{adminUserId}}', 'Assigned', '{{seededAt:O}}', {{(isAssignedManager ? "NULL" : $"'{seededAt:O}'")}});

            INSERT INTO mission.drones (id, code, name, status, specifications, registration_number, registration_date, registration_expiry_date)
            VALUES ('{{droneId}}', '{{($"DRN-{droneId:N}")[..15]}}', 'F450 Drone', 'AVAILABLE'::system.drone_status, '{"capabilities":["BASELINE_MAPPING","PLANT_HEALTH"]}'::jsonb, '{{($"VN-{droneId:N}")[..8].ToUpperInvariant()}}', '2020-01-01', '2030-01-01');
            """);

        if (revisionId == Guid.Empty)
        {
            revisionId = Guid.NewGuid();
            var screensDiseaseSql = serviceCode == "COMBO" ? "TRUE" : "FALSE";
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.survey_service_revisions (id, survey_service_id, version_number, name, description, maps_poles, screens_disease, effective_from, created_by, created_at, reason_code)
                VALUES ('{{revisionId}}', '{{serviceId}}', 1, '{{serviceCode}} Service', 'Test Service', TRUE, {{screensDiseaseSql}}, '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');
                """);
        }

        if (priceVersionId == Guid.Empty)
        {
            priceVersionId = Guid.NewGuid();
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.survey_service_prices (id, survey_service_id, version_number, price_per_pole, currency, effective_from, created_by, created_at, reason_code)
                VALUES ('{{priceVersionId}}', '{{serviceId}}', 1, {{pricePerPole}}, 'VND', '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');
                """);
        }

        if (!hasBundle)
        {
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.survey_service_revisions
                  (id, survey_service_id, version_number, name, description, maps_poles, screens_disease, effective_from, created_by, created_at, reason_code)
                SELECT gen_random_uuid(), s.id, 1, s.code || ' Service', 'Test Service', TRUE, (s.code = 'COMBO'), '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT'
                FROM survey.survey_services s
                WHERE NOT EXISTS (SELECT 1 FROM survey.survey_service_revisions r WHERE r.survey_service_id = s.id);

                INSERT INTO survey.survey_service_prices
                  (id, survey_service_id, version_number, price_per_pole, currency, effective_from, created_by, created_at, reason_code)
                SELECT gen_random_uuid(), s.id, 1, {{pricePerPole}}, 'VND', '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT'
                FROM survey.survey_services s
                WHERE NOT EXISTS (SELECT 1 FROM survey.survey_service_prices p WHERE p.survey_service_id = s.id);

                INSERT INTO survey.v3_survey_deposit_policies (id, version_number, amount, currency, effective_from, created_by, created_at, reason_code)
                VALUES ('{{depositPolicyId}}', 1, 100000, 'VND', '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');

                INSERT INTO survey.claim_policies (id, version_number, calendar_window_days, time_zone_id, exclude_notice_date, effective_from, created_by, created_at, reason_code)
                VALUES ('{{claimPolicyId}}', 1, 7, 'Asia/Ho_Chi_Minh', TRUE, '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');

                INSERT INTO survey.cancellation_policies (id, version_number, refundable_before_capture, retain_deposit_after_capture, allowed_free_no_show_reschedules, owner_cancellation_cutoff_hours, operational_postponement_refundable, service_failure_refundable, effective_from, created_by, created_at, reason_code)
                VALUES ('{{cancellationPolicyId}}', 1, TRUE, TRUE, 1, {{ownerCancellationCutoffHours}}, TRUE, TRUE, '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');

                INSERT INTO survey.business_policy_versions (id, stream_key, version_number, survey_deposit_policy_id, claim_policy_id, cancellation_policy_id, service_revision_ids, pricing_currency, policy_fingerprint, effective_from, created_by, created_at, reason_code)
                VALUES ('{{policyVersionId}}', 'DEFAULT', 1, '{{depositPolicyId}}', '{{claimPolicyId}}', '{{cancellationPolicyId}}', ARRAY(SELECT id FROM survey.survey_service_revisions WHERE version_number = 1), 'VND', '{{policyFingerprint}}', '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT');

                INSERT INTO survey.manager_flight_deadline_policies
                  (id, version_number, default_deadline_days, min_allowed_deadline_days, max_allowed_deadline_days, allow_per_order_override, time_zone_id, effective_from, created_by, created_at, reason_code)
                SELECT gen_random_uuid(), 1, 7, 1, 30, TRUE, 'Asia/Ho_Chi_Minh', '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT'
                WHERE NOT EXISTS (SELECT 1 FROM survey.manager_flight_deadline_policies WHERE effective_to IS NULL);

                INSERT INTO survey.field_checkin_policies
                  (id, version_number, require_for_start_flight, challenge_ttl_seconds,
                   challenge_reuse_min_remaining_seconds, enforce_captured_after_challenge,
                   max_capture_age_seconds, max_future_skew_seconds, max_gps_accuracy_meters,
                   farm_buffer_meters, out_of_range_mode, max_evidences_per_stage_per_attempt,
                   max_file_size_bytes, effective_from, created_by, created_at, reason_code)
                SELECT gen_random_uuid(), 1, FALSE, 300, 60, TRUE, 300, 60, 150, 300,
                       'STRICT_REJECT'::system.field_checkin_out_of_range_mode, 3, 5242880,
                       '{{seededAt:O}}', '{{adminUserId}}', '{{seededAt:O}}', 'INIT'
                WHERE NOT EXISTS (SELECT 1 FROM survey.field_checkin_policies WHERE effective_to IS NULL);
                """);
            revisionId = await ScalarSqlAsync<Guid>($"SELECT id FROM survey.survey_service_revisions WHERE survey_service_id = '{serviceId}' ORDER BY version_number ASC LIMIT 1;");
            priceVersionId = await ScalarSqlAsync<Guid>($"SELECT id FROM survey.survey_service_prices WHERE survey_service_id = '{serviceId}' ORDER BY version_number ASC LIMIT 1;");
        }

        if (isFollowUp)
        {
            var prevAt = now.AddDays(-20);
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.survey_requests
                  (id, request_number, kind, tenant_id, farm_id, requested_by_user_id,
                   survey_service_id, caller_scope, idempotency_key, applicant_name,
                   applicant_email, applicant_phone, farm_name, farm_address,
                   approximate_area_ha, map_location, status)
                VALUES
                  ('{{previousRequestId}}', '{{($"REQ-{previousRequestId:N}")[..15]}}', 'EXISTING_FARM_SURVEY', '{{tenantId}}', '{{farmId}}', '{{ownerUserId}}',
                   '{{serviceId}}', 'tenant:{{tenantId}}', '{{($"IDEM-{previousRequestId:N}")[..15]}}', 'Owner',
                   'owner@test.local', '0900000000', 'Test Orchard', 'Addr',
                   1.0000, ST_SetSRID(ST_MakePoint(106.5, 10.5), 4326), 'APPROVED');

                INSERT INTO survey.survey_orders
                  (id, order_number, tenant_id, farm_id, survey_request_id,
                   survey_service_id, scope, requires_baseline_mapping, status,
                   currency, deposit_amount, deposit_payment_status,
                   business_policy_version_id, created_at, updated_at)
                VALUES
                  ('{{previousOrderId}}', '{{($"ORD-{previousOrderId:N}")[..15]}}', '{{tenantId}}', '{{farmId}}', '{{previousRequestId}}',
                   '{{serviceId}}', 'V3'::system.contract_scope, TRUE, 'COMPLETED'::system.survey_order_status,
                   'VND', 100000, 'PAID'::system.survey_payment_status,
                   '{{policyVersionId}}', '{{prevAt:O}}', '{{prevAt:O}}');

                INSERT INTO farm.farm_boundaries
                  (id, tenant_id, farm_id, version_number, geometry, source, source_survey_request_id,
                   submitted_by, status, reviewed_by, reviewed_at, review_reason, created_at, updated_at)
                VALUES
                  ('{{baselineBoundaryId}}', '{{tenantId}}', '{{farmId}}', 1,
                   ST_GeomFromText('POLYGON((106.49 10.49, 106.51 10.49, 106.51 10.51, 106.49 10.51, 106.49 10.49))', 4326),
                   'SYSTEM_MANAGER'::system.farm_boundary_source, '{{previousRequestId}}',
                   '{{managerUserId}}', 'APPROVED'::system.farm_boundary_status,
                   '{{ownerUserId}}', '{{prevAt:O}}', 'Approved', '{{prevAt:O}}', '{{prevAt:O}}');

                INSERT INTO farm.farm_base_map_versions
                  (id, tenant_id, farm_id, version_number, is_baseline, baseline_map_version_id,
                   source_survey_order_id, farm_boundary_version_id, status,
                   published_by, published_at, created_at, updated_at)
                VALUES
                  ('{{baselineMapVersionId}}', '{{tenantId}}', '{{farmId}}', 1, TRUE, '{{baselineMapVersionId}}',
                   '{{previousOrderId}}', '{{baselineBoundaryId}}', 'PUBLISHED'::system.farm_base_map_status,
                   '{{adminUserId}}', '{{prevAt:O}}', '{{prevAt:O}}', '{{prevAt:O}}');

                INSERT INTO survey.survey_results
                  (id, survey_order_id, tenant_id, farm_id, service_type, status, provenance,
                   reviewed_by, reviewed_at, published_by, published_at)
                VALUES
                  ('{{Guid.NewGuid()}}', '{{previousOrderId}}', '{{tenantId}}', '{{farmId}}', 'PLANT_HEALTH', 'PUBLISHED', jsonb_build_object(),
                   '{{adminUserId}}', '{{prevAt:O}}', '{{adminUserId}}', '{{prevAt:O}}');
                """);
        }

        var appStart = proposedCaptureStartAt ?? now.AddHours(-1);
        var appEnd = appStart.AddHours(4);
        var orderStatusSql = UpperSnake(initialStatus.ToString());
        var depositStatusSql = isSatisfiedDeposit ? "PAID" : "PENDING";
        var obligationStatusSql = isSatisfiedDeposit ? "SATISFIED" : "PENDING";
        var allocatedSql = isSatisfiedDeposit ? "100000" : "0";
        var satisfiedAtSql = isSatisfiedDeposit ? $"'{seededAt:O}'" : "NULL";
        var appStatusSql = hasConfirmedAppointment ? "CONFIRMED" : "PROPOSED";
        var confirmedBySql = hasConfirmedAppointment ? $"'{ownerUserId}'" : "NULL";
        var confirmedAtSql = hasConfirmedAppointment ? $"'{seededAt:O}'" : "NULL";
        var receiptId = Guid.NewGuid();
        var prevOrderSql = isFollowUp ? $"'{previousOrderId}'" : "NULL";
        var baseMapSql = isFollowUp ? $"'{baselineMapVersionId}'" : "NULL";

        await ExecuteSqlAsync($$"""
            INSERT INTO survey.survey_requests
              (id, request_number, kind, tenant_id, farm_id, requested_by_user_id,
               survey_service_id, caller_scope, idempotency_key, applicant_name,
               applicant_email, applicant_phone, farm_name, farm_address,
               approximate_area_ha, map_location, status)
            VALUES
              ('{{requestId}}', '{{($"REQ-{requestId:N}")[..15]}}', 'EXISTING_FARM_SURVEY', '{{tenantId}}', '{{farmId}}', '{{ownerUserId}}',
               '{{serviceId}}', 'tenant:{{tenantId}}', '{{($"IDEM-{requestId:N}")[..15]}}', 'Applicant',
               'owner@test.local', '0900000000', 'Test Orchard', 'Addr',
               1.0000, ST_SetSRID(ST_MakePoint(106.5, 10.5), 4326), 'APPROVED');

            INSERT INTO survey.survey_orders
              (id, order_number, tenant_id, farm_id, survey_request_id,
               survey_service_id, survey_service_price_id, price_per_pole_snapshot,
               scope, requires_baseline_mapping, status,
               currency, deposit_amount, deposit_payment_status, deposit_obligation_id,
               business_policy_version_id, previous_compatible_order_id,
               baseline_map_version_id, farm_base_map_version_id,
               last_owner_confirmed_capture_start_at, created_at, updated_at)
            VALUES
              ('{{orderId}}', '{{($"ORD-{orderId:N}")[..15]}}', '{{tenantId}}', '{{farmId}}', '{{requestId}}',
               '{{serviceId}}', '{{priceVersionId}}', {{pricePerPole}},
               'V3'::system.contract_scope, {{(isFollowUp ? "FALSE" : "TRUE")}}, '{{orderStatusSql}}'::system.survey_order_status,
               'VND', 100000, '{{depositStatusSql}}'::system.survey_payment_status, '{{obligationId}}',
               '{{policyVersionId}}', {{prevOrderSql}},
               {{baseMapSql}}, {{baseMapSql}},
               {{(hasConfirmedAppointment ? $"'{appStart:O}'" : "NULL")}}, '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.order_commercial_snapshots
              (survey_order_id, business_policy_version_id, policy_fingerprint,
               survey_service_revision_id, survey_service_revision_version, service_code,
               maps_poles, screens_disease, price_version_id, price_version_number,
               price_per_pole, currency, deposit_policy_id, deposit_version_number,
               deposit_amount, claim_policy_id, claim_policy_version_number,
               claim_window_days, claim_time_zone_id, exclude_notice_date,
               cancellation_policy_id, cancellation_policy_version_number,
               refundable_before_capture, retain_deposit_after_capture,
               allowed_free_no_show_reschedules, owner_cancellation_cutoff_hours, evaluated_at, created_at)
            VALUES
              ('{{orderId}}', '{{policyVersionId}}', '{{policyFingerprint}}',
               '{{revisionId}}', 1, '{{serviceCode}}',
               TRUE, {{(serviceCode == "COMBO" ? "TRUE" : "FALSE")}}, '{{priceVersionId}}', 1,
               {{pricePerPole}}, 'VND', '{{depositPolicyId}}', 1,
               100000, '{{claimPolicyId}}', 1,
               7, 'Asia/Ho_Chi_Minh', TRUE,
               '{{cancellationPolicyId}}', 1,
               TRUE, TRUE,
               1, {{ownerCancellationCutoffHours}}, '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.survey_deposit_obligations
              (id, survey_order_id, tenant_id, farm_id, business_policy_version_id,
               deposit_policy_id, amount, currency, allocated_amount, status,
               created_at, satisfied_at, cancelled_at)
            VALUES
              ('{{obligationId}}', '{{orderId}}', '{{tenantId}}', '{{farmId}}',
               '{{policyVersionId}}', '{{depositPolicyId}}', 100000, 'VND', {{allocatedSql}},
               '{{obligationStatusSql}}'::system.survey_deposit_obligation_status,
               '{{seededAt:O}}', {{satisfiedAtSql}}, NULL);

            INSERT INTO survey.survey_appointments
              (id, survey_order_id, purpose, proposed_start_at, proposed_end_at,
               revision_number, previous_appointment_id, proposed_by_system_manager_id,
               status, confirmed_by_tenant_owner_id, confirmed_at, reschedule_reason,
               created_at, updated_at)
            VALUES
              ('{{appointmentId}}', '{{orderId}}', 'CAPTURE'::system.survey_appointment_purpose,
               '{{appStart:O}}', '{{appEnd:O}}', 1, NULL, '{{managerUserId}}',
               '{{appStatusSql}}'::system.survey_appointment_status,
               {{confirmedBySql}}, {{confirmedAtSql}}, NULL, '{{seededAt:O}}', '{{seededAt:O}}');
            """);

        if (isSatisfiedDeposit)
        {
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.survey_funding_receipts
                  (id, tenant_id, survey_order_id, deposit_obligation_id, provider,
                   provider_transaction_id, amount, currency, payment_reference,
                   payload_fingerprint, received_at, created_at)
                VALUES
                  ('{{receiptId}}', '{{tenantId}}', '{{orderId}}', '{{obligationId}}', 'sepay',
                   '{{($"TX-{receiptId:N}")[..15]}}', 100000, 'VND', 'REF-{{receiptId:N}}', 'FP-{{receiptId:N}}',
                   '{{seededAt:O}}', '{{seededAt:O}}');

                INSERT INTO survey.survey_funding_allocations
                  (id, funding_receipt_id, survey_order_id, deposit_obligation_id,
                   allocated_amount, currency, allocated_at)
                VALUES
                  (gen_random_uuid(), '{{receiptId}}', '{{orderId}}', '{{obligationId}}',
                   100000, 'VND', '{{seededAt:O}}');
                """);
        }

        return new ApiGraph(
            tenantId,
            membershipId,
            farmId,
            droneId,
            orderId,
            requestId,
            appointmentId,
            managerUserId,
            profileId,
            ownerUserId,
            adminUserId,
            obligationId,
            policyVersionId,
            serviceId,
            revisionId,
            priceVersionId,
            depositPolicyId,
            claimPolicyId,
            cancellationPolicyId,
            appStart,
            appEnd,
            isFollowUp ? baselineMapVersionId : null,
            isFollowUp ? baselineBoundaryId : null);
    }

    protected async Task<ApiGraph> SeedFollowUpOrderAsync(
        ApiGraph baseGraph,
        Guid baselineMapVersionId,
        SurveyOrderStatus initialStatus = SurveyOrderStatus.Processing,
        int pricePerPole = 100_000)
    {
        var reqId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var obligationId = Guid.NewGuid();
        var appointmentId = Guid.NewGuid();
        var receiptId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var seededAt = now.AddMinutes(-5);
        var appStart = now.AddDays(2);
        var appEnd = appStart.AddHours(4);
        var orderStatusSql = UpperSnake(initialStatus.ToString());
        const string fp = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        await ExecuteSqlAsync($$"""
            INSERT INTO survey.survey_results
              (id, survey_order_id, tenant_id, farm_id, service_type, status, provenance,
               reviewed_by, reviewed_at, published_by, published_at)
            SELECT '{{Guid.NewGuid()}}', '{{baseGraph.OrderId}}', '{{baseGraph.TenantId}}', '{{baseGraph.FarmId}}',
                   'PLANT_HEALTH', 'PUBLISHED', jsonb_build_object(),
                   '{{baseGraph.AdminUserId}}', '{{seededAt:O}}', '{{baseGraph.AdminUserId}}', '{{seededAt:O}}'
            WHERE NOT EXISTS (SELECT 1 FROM survey.survey_results WHERE survey_order_id = '{{baseGraph.OrderId}}' AND status = 'PUBLISHED');

            INSERT INTO survey.survey_requests
              (id, request_number, kind, tenant_id, farm_id, requested_by_user_id,
               survey_service_id, caller_scope, idempotency_key, applicant_name,
               applicant_email, applicant_phone, farm_name, farm_address,
               approximate_area_ha, map_location, status)
            VALUES
              ('{{reqId}}', '{{($"REQ-{reqId:N}")[..15]}}', 'EXISTING_FARM_SURVEY', '{{baseGraph.TenantId}}', '{{baseGraph.FarmId}}', '{{baseGraph.OwnerUserId}}',
               '{{baseGraph.ServiceId}}', 'tenant:{{baseGraph.TenantId}}', '{{($"IDEM-{reqId:N}")[..15]}}', 'Owner',
               'owner@test.local', '0900000000', 'Test Orchard', 'Binh Thuan Test Addr',
               2.5000, ST_SetSRID(ST_MakePoint(106.5, 10.5), 4326), 'APPROVED');

            INSERT INTO survey.survey_orders
              (id, order_number, tenant_id, farm_id, survey_request_id,
               survey_service_id, survey_service_price_id, price_per_pole_snapshot,
               scope, requires_baseline_mapping, status,
               currency, deposit_amount, deposit_payment_status, deposit_obligation_id,
               business_policy_version_id, previous_compatible_order_id,
               baseline_map_version_id, farm_base_map_version_id,
               last_owner_confirmed_capture_start_at, created_at, updated_at)
            VALUES
              ('{{orderId}}', '{{($"ORD-{orderId:N}")[..15]}}', '{{baseGraph.TenantId}}', '{{baseGraph.FarmId}}', '{{reqId}}',
               '{{baseGraph.ServiceId}}', '{{baseGraph.PriceVersionId}}', {{pricePerPole}},
               'V3'::system.contract_scope, FALSE, '{{orderStatusSql}}'::system.survey_order_status,
               'VND', 100000, 'PAID'::system.survey_payment_status, '{{obligationId}}',
               '{{baseGraph.PolicyVersionId}}', '{{baseGraph.OrderId}}',
               '{{baselineMapVersionId}}', '{{baselineMapVersionId}}',
               '{{appStart:O}}', '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.order_commercial_snapshots
              (survey_order_id, business_policy_version_id, policy_fingerprint,
               survey_service_revision_id, survey_service_revision_version, service_code,
               maps_poles, screens_disease, price_version_id, price_version_number,
               price_per_pole, currency, deposit_policy_id, deposit_version_number,
               deposit_amount, claim_policy_id, claim_policy_version_number,
               claim_window_days, claim_time_zone_id, exclude_notice_date,
               cancellation_policy_id, cancellation_policy_version_number,
               refundable_before_capture, retain_deposit_after_capture,
               allowed_free_no_show_reschedules, owner_cancellation_cutoff_hours, evaluated_at, created_at)
            VALUES
              ('{{orderId}}', '{{baseGraph.PolicyVersionId}}', '{{fp}}',
               '{{baseGraph.ServiceRevisionId}}', 1, 'MAP',
               TRUE, FALSE, '{{baseGraph.PriceVersionId}}', 1,
               {{pricePerPole}}, 'VND', '{{baseGraph.DepositPolicyId}}', 1,
               100000, '{{baseGraph.ClaimPolicyId}}', 1,
               7, 'Asia/Ho_Chi_Minh', TRUE,
               '{{baseGraph.CancellationPolicyId}}', 1,
               TRUE, TRUE,
               1, 0, '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.survey_deposit_obligations
              (id, survey_order_id, tenant_id, farm_id, business_policy_version_id,
               deposit_policy_id, amount, currency, allocated_amount, status,
               created_at, satisfied_at, cancelled_at)
            VALUES
              ('{{obligationId}}', '{{orderId}}', '{{baseGraph.TenantId}}', '{{baseGraph.FarmId}}',
               '{{baseGraph.PolicyVersionId}}', '{{baseGraph.DepositPolicyId}}', 100000, 'VND', 100000,
               'SATISFIED'::system.survey_deposit_obligation_status,
               '{{seededAt:O}}', '{{seededAt:O}}', NULL);

            INSERT INTO survey.survey_appointments
              (id, survey_order_id, purpose, proposed_start_at, proposed_end_at,
               revision_number, previous_appointment_id, proposed_by_system_manager_id,
               status, confirmed_by_tenant_owner_id, confirmed_at, reschedule_reason,
               created_at, updated_at)
            VALUES
              ('{{appointmentId}}', '{{orderId}}', 'CAPTURE'::system.survey_appointment_purpose,
               '{{appStart:O}}', '{{appEnd:O}}', 1, NULL, '{{baseGraph.ManagerUserId}}',
               'CONFIRMED'::system.survey_appointment_status,
               '{{baseGraph.OwnerUserId}}', '{{seededAt:O}}', NULL, '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.survey_funding_receipts
              (id, tenant_id, survey_order_id, deposit_obligation_id, provider,
               provider_transaction_id, amount, currency, payment_reference,
               payload_fingerprint, received_at, created_at)
            VALUES
              ('{{receiptId}}', '{{baseGraph.TenantId}}', '{{orderId}}', '{{obligationId}}', 'sepay',
               '{{($"TX-{receiptId:N}")[..15]}}', 100000, 'VND', 'REF-{{receiptId:N}}', 'FP-{{receiptId:N}}',
               '{{seededAt:O}}', '{{seededAt:O}}');

            INSERT INTO survey.survey_funding_allocations
              (id, funding_receipt_id, survey_order_id, deposit_obligation_id,
               allocated_amount, currency, allocated_at)
            VALUES
              (gen_random_uuid(), '{{receiptId}}', '{{orderId}}', '{{obligationId}}',
               100000, 'VND', '{{seededAt:O}}');
            """);

        return baseGraph with
        {
            OrderId = orderId,
            RequestId = reqId,
            ObligationId = obligationId,
            AppointmentId = appointmentId,
            AppStartAt = appStart,
            AppEndAt = appEnd,
            FarmBaseMapVersionId = baselineMapVersionId
        };
    }

    protected async Task EnsureFullActivationBundleAsync(Guid adminUserId)
    {
        await using var conn = new NpgsqlConnection(Factory.ConnectionString);
        await conn.OpenAsync();
        await ExecuteSqlAsync($$"""
            INSERT INTO identity.users (id, email, password_hash, full_name, status)
            VALUES ('{{adminUserId}}', 'admin-{{adminUserId:N}}@test.local', 'hash', 'Admin', 'ACTIVE'::system.user_status)
            ON CONFLICT (id) DO NOTHING;

            INSERT INTO survey.survey_service_revisions
              (id, survey_service_id, version_number, name, description, maps_poles, screens_disease, effective_from, created_by, created_at, reason_code)
            SELECT gen_random_uuid(), s.id, 1, s.code || ' Service', 'Seeded', TRUE, (s.code = 'COMBO'), NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT'
            FROM survey.survey_services s
            WHERE NOT EXISTS (SELECT 1 FROM survey.survey_service_revisions r WHERE r.survey_service_id = s.id);

            INSERT INTO survey.survey_service_prices
              (id, survey_service_id, version_number, price_per_pole, currency, effective_from, created_by, created_at, reason_code)
            SELECT gen_random_uuid(), s.id, 1, 5000, 'VND', NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT'
            FROM survey.survey_services s
            WHERE NOT EXISTS (SELECT 1 FROM survey.survey_service_prices p WHERE p.survey_service_id = s.id);
            """);

        var hasActivation = await ScalarSqlAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM survey.business_policy_activation WHERE public_intake_enabled = TRUE AND capture_enabled = TRUE AND release_enabled = TRUE);");
        if (hasActivation) return;

        var bundleId = await ScalarSqlAsync<Guid?>("SELECT id FROM survey.business_policy_versions ORDER BY effective_from DESC LIMIT 1;");
        if (bundleId is null)
        {
            var depId = Guid.NewGuid();
            var clmId = Guid.NewGuid();
            var canId = Guid.NewGuid();
            bundleId = Guid.NewGuid();
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.v3_survey_deposit_policies (id, version_number, amount, currency, effective_from, created_by, created_at, reason_code)
                VALUES ('{{depId}}', 1, 100000, 'VND', NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT');
                INSERT INTO survey.claim_policies (id, version_number, calendar_window_days, time_zone_id, exclude_notice_date, effective_from, created_by, created_at, reason_code)
                VALUES ('{{clmId}}', 1, 7, 'Asia/Ho_Chi_Minh', TRUE, NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT');
                INSERT INTO survey.cancellation_policies (id, version_number, refundable_before_capture, retain_deposit_after_capture, allowed_free_no_show_reschedules, owner_cancellation_cutoff_hours, operational_postponement_refundable, service_failure_refundable, effective_from, created_by, created_at, reason_code)
                VALUES ('{{canId}}', 1, TRUE, TRUE, 1, 0, TRUE, TRUE, NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT');
                INSERT INTO survey.business_policy_versions (id, stream_key, version_number, survey_deposit_policy_id, claim_policy_id, cancellation_policy_id, service_revision_ids, pricing_currency, policy_fingerprint, effective_from, created_by, created_at, reason_code)
                VALUES ('{{bundleId}}', 'DEFAULT', 1, '{{depId}}', '{{clmId}}', '{{canId}}', ARRAY(SELECT id FROM survey.survey_service_revisions WHERE version_number = 1), 'VND', '{{new string('a', 64)}}', NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT');
                """);
        }
        else
        {
            await ExecuteSqlAsync($$"""
                UPDATE survey.business_policy_versions
                SET service_revision_ids = ARRAY(SELECT id FROM survey.survey_service_revisions WHERE version_number = 1)
                WHERE id = '{{bundleId}}';
                """);
        }

        await ExecuteSqlAsync($$"""
            INSERT INTO survey.manager_flight_deadline_policies
              (id, version_number, default_deadline_days, min_allowed_deadline_days, max_allowed_deadline_days, allow_per_order_override, time_zone_id, effective_from, created_by, created_at, reason_code)
            SELECT gen_random_uuid(), 1, 7, 1, 30, TRUE, 'Asia/Ho_Chi_Minh', NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT'
            WHERE NOT EXISTS (SELECT 1 FROM survey.manager_flight_deadline_policies WHERE effective_to IS NULL);

            INSERT INTO survey.field_checkin_policies
              (id, version_number, require_for_start_flight, challenge_ttl_seconds,
               challenge_reuse_min_remaining_seconds, enforce_captured_after_challenge,
               max_capture_age_seconds, max_future_skew_seconds, max_gps_accuracy_meters,
               farm_buffer_meters, out_of_range_mode, max_evidences_per_stage_per_attempt,
               max_file_size_bytes, effective_from, created_by, created_at, reason_code)
            SELECT gen_random_uuid(), 1, FALSE, 300, 60, TRUE, 300, 60, 150, 300,
                   'STRICT_REJECT'::system.field_checkin_out_of_range_mode, 3, 5242880,
                   NOW() - INTERVAL '1 hour', '{{adminUserId}}', NOW() - INTERVAL '1 hour', 'INIT'
            WHERE NOT EXISTS (SELECT 1 FROM survey.field_checkin_policies WHERE effective_to IS NULL);
            """);

        var singletonId = BusinessPolicyActivation.SingletonId;
        var existingActivationId = await ScalarSqlAsync<Guid?>(
            $"SELECT id FROM survey.business_policy_activation WHERE id = '{singletonId}';");
        var decisionId = Guid.NewGuid();
        if (existingActivationId is Guid actId)
        {
            await ExecuteSqlAsync($$"""
                UPDATE survey.business_policy_activation
                SET active_business_policy_version_id = '{{bundleId}}',
                    last_decision_id = '{{decisionId}}',
                    public_intake_enabled = TRUE,
                    capture_enabled = TRUE,
                    release_enabled = TRUE,
                    activated_by = '{{adminUserId}}',
                    activated_at = NOW(),
                    reason_code = 'TEST_ACTIVE'
                WHERE id = '{{actId}}';
                """);
        }
        else
        {
            await ExecuteSqlAsync($$"""
                INSERT INTO survey.business_policy_activation
                  (id, active_business_policy_version_id, last_decision_id, public_intake_enabled, capture_enabled, release_enabled, activated_by, activated_at, reason_code)
                VALUES
                  ('{{singletonId}}', '{{bundleId}}', '{{decisionId}}', TRUE, TRUE, TRUE, '{{adminUserId}}', NOW() - INTERVAL '1 minute', 'TEST_ACTIVE');

                INSERT INTO survey.business_policy_activation_decisions
                  (id, activation_id, business_policy_version_id, public_intake_enabled, capture_enabled, release_enabled, changed_by, changed_at, reason_code)
                VALUES
                  ('{{decisionId}}', '{{singletonId}}', '{{bundleId}}', TRUE, TRUE, TRUE, '{{adminUserId}}', NOW() - INTERVAL '1 minute', 'TEST_ACTIVE');
                """);
        }
    }

    protected async Task<(Guid AttemptId, Guid MissionId)> SeedPreparedAttemptAsync(
        ApiGraph graph,
        string attemptStatus = "PREFLIGHT_READY",
        string missionStatus = "SCHEDULED",
        bool preflightPassed = true,
        bool isDiseaseRevisit = false)
    {
        var attemptId = Guid.NewGuid();
        var missionId = Guid.NewGuid();
        var definitionId = await ScalarSqlAsync<Guid?>(
            "SELECT id FROM mission.preflight_checklist_definitions WHERE status = 'ACTIVE'::system.preflight_checklist_definition_status LIMIT 1;");
        if (definitionId is null)
        {
            definitionId = Guid.NewGuid();
            await ExecuteSqlAsync($$"""
                INSERT INTO mission.preflight_checklist_definitions
                  (id, code, version_number, status, items, effective_from, retired_at, created_by, created_at)
                VALUES
                  ('{{definitionId}}', 'DEFAULT_PREFLIGHT', 1, 'ACTIVE'::system.preflight_checklist_definition_status,
                   '[{"code":"BAT","label":"Battery","required":true}]'::jsonb, NOW() - INTERVAL '1 hour', NULL, '{{graph.AdminUserId}}', NOW())
                ON CONFLICT DO NOTHING;
                """);
            definitionId = await ScalarSqlAsync<Guid>(
                "SELECT id FROM mission.preflight_checklist_definitions WHERE status = 'ACTIVE'::system.preflight_checklist_definition_status LIMIT 1;");
        }

        var now = DateTimeOffset.UtcNow;
        var prepOpId = Guid.NewGuid();
        var preflightOpId = Guid.NewGuid();
        var historyId = Guid.NewGuid();
        var startedSql = missionStatus is "IN_FLIGHT" or "FLIGHT_COMPLETED" or "COMPLETED" or "FLIGHT_FAILED" or "AWAITING_REVIEW" or "READY_FOR_PROCESSING" or "PROCESSING_FAILED" ? $"'{now.AddMinutes(-5):O}'" : "NULL";
        var endedSql = missionStatus is "FLIGHT_COMPLETED" or "COMPLETED" or "FLIGHT_FAILED" or "AWAITING_REVIEW" or "READY_FOR_PROCESSING" or "PROCESSING_FAILED" ? $"'{now.AddMinutes(-1):O}'" : "NULL";
        var attemptStartedSql = attemptStatus is "IN_FLIGHT" or "AWAITING_UPLOAD" or "UPLOADED" or "PROCESSING" or "ACCEPTED" or "FLIGHT_FAILED" or "REFLIGHT_REQUIRED" ? $"'{now.AddMinutes(-5):O}'" : "NULL";
        var attemptEndedSql = attemptStatus is "AWAITING_UPLOAD" or "UPLOADED" or "PROCESSING" or "ACCEPTED" or "FLIGHT_FAILED" ? $"'{now.AddMinutes(-1):O}'" : "NULL";
        var suitableSql = preflightPassed ? "TRUE" : "FALSE";
        var notesSql = preflightPassed ? "NULL" : "'High wind speed'";
        var missionPurpose = isDiseaseRevisit ? "PLANT_HEALTH" : "CAPTURE";

        var droneMissionUpdateSql = missionStatus == "IN_FLIGHT"
            ? $"UPDATE mission.drones SET status = 'IN_MISSION'::system.drone_status WHERE id = '{graph.DroneId}';"
            : string.Empty;

        await ExecuteSqlAsync($$"""
            INSERT INTO mission.drone_missions
              (id, tenant_id, farm_id, drone_id, mission_code, mission_purpose, preparation_operation_id,
               requires_baseline_completion, status, scheduled_at, scheduled_end_at, started_at, ended_at,
               pilot_user_id, created_by, survey_order_id,
               preflight_operation_id, preflight_checklist_version, preflight_checklist_answers,
               preflight_suitable_for_flight, preflight_confirmed_at, preflight_confirmed_by, preflight_notes,
               created_at, updated_at)
            VALUES
              ('{{missionId}}', '{{graph.TenantId}}', '{{graph.FarmId}}', '{{graph.DroneId}}',
               '{{($"MIS-{missionId:N}")[..15]}}', '{{missionPurpose}}'::system.mission_purpose, '{{prepOpId}}',
               FALSE, '{{missionStatus}}'::system.mission_status,
               '{{graph.AppStartAt:O}}', '{{graph.AppEndAt:O}}', {{startedSql}}, {{endedSql}},
               '{{graph.ManagerUserId}}', '{{graph.ManagerUserId}}', '{{graph.OrderId}}',
               '{{preflightOpId}}', 'DEFAULT_PREFLIGHT:1', '{"BAT":true}'::jsonb,
               {{suitableSql}}, '{{now.AddMinutes(-6):O}}', '{{graph.ManagerUserId}}', {{notesSql}},
               '{{now:O}}', '{{now:O}}');
            {{droneMissionUpdateSql}}

            INSERT INTO mission.mission_preflight_checklists
              (id, mission_id, checklist_definition_id, client_operation_id, status,
               definition_snapshot, responses, device_completed_at, completed_by, completed_at,
               server_received_at, unsuitable_condition_notes)
            VALUES
              (gen_random_uuid(), '{{missionId}}', '{{definitionId}}', '{{preflightOpId}}',
               'COMPLETED'::system.mission_preflight_checklist_status,
               '[{"code":"BAT","label":"Battery","required":true}]'::jsonb, '{"BAT":true}'::jsonb,
               '{{now.AddMinutes(-6):O}}', '{{graph.ManagerUserId}}', '{{now.AddMinutes(-6):O}}',
               '{{now.AddMinutes(-6):O}}', {{notesSql}});

            INSERT INTO survey.capture_attempts
              (id, order_id, tenant_id, farm_id, attempt_index, status, version,
               started_at, ended_at, created_at, updated_at, last_predecessor_history_id)
            VALUES
              ('{{attemptId}}', '{{graph.OrderId}}', '{{graph.TenantId}}', '{{graph.FarmId}}', 1,
               '{{attemptStatus}}'::system.capture_attempt_status, 1,
               {{attemptStartedSql}}, {{attemptEndedSql}}, '{{now:O}}', '{{now:O}}', '{{historyId}}');

            INSERT INTO survey.capture_attempt_history
              (id, capture_attempt_id, transition_sequence, action, from_status, to_status,
               actor_id, source, reason, correlation_id, created_at)
            VALUES
              ('{{historyId}}', '{{attemptId}}', 1, 'PREPARED', NULL,
               '{{attemptStatus}}'::system.capture_attempt_status, '{{graph.ManagerUserId}}',
               'TEST_FIXTURE', 'Seeded attempt', '{{Guid.NewGuid()}}', '{{now:O}}');

            UPDATE mission.drone_missions
            SET capture_attempt_id = '{{attemptId}}'
            WHERE id = '{{missionId}}';
            """);

        return (attemptId, missionId);
    }

    protected async Task<Guid> SeedMissionMediaAsync(
        ApiGraph graph,
        Guid missionId,
        byte[] contentBytes,
        bool uploadToFakeStorage = true,
        string? overrideSha256 = null,
        string fileName = "IMG_0001.JPG",
        string mediaRole = "RAW_IMAGE")
    {
        var mediaId = Guid.NewGuid();
        var storageKey = $"missions/{missionId:D}/{mediaId:N}_{fileName}";
        var storageUri = $"minio://{AgriDroneApiWebFactory.TestBucket}/{storageKey}";
        var realSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(contentBytes));
        var storedSha = overrideSha256 ?? realSha;
        if (uploadToFakeStorage)
        {
            Factory.ObjectStorage.SeedObject(storageUri, contentBytes, "image/jpeg");
        }

        await ExecuteSqlAsync($$"""
            INSERT INTO media.media_assets
              (id, tenant_id, farm_id, media_type, mime_type, provider, storage_key, storage_status,
               file_size_bytes, checksum, url, uploaded_by, created_at, updated_at)
            VALUES
              ('{{mediaId}}', '{{graph.TenantId}}', '{{graph.FarmId}}', 'IMAGE'::system.media_type,
               'image/jpeg', 'minio', '{{storageKey}}', 'ACTIVE'::system.media_storage_status,
               {{contentBytes.LongLength}}, '{{storedSha}}', '{{storageUri}}',
               '{{graph.ManagerUserId}}', NOW(), NOW());

            INSERT INTO mission.mission_media
              (mission_id, media_id, media_role, captured_at, created_at)
            VALUES
              ('{{missionId}}', '{{mediaId}}', '{{mediaRole}}'::system.mission_media_role, NOW(), NOW());
            """);

        return mediaId;
    }

    protected async Task SeedMissionTelemetryAsync(ApiGraph graph, Guid missionId)
    {
        var now = DateTimeOffset.UtcNow;
        var t1 = now.AddMinutes(-4);
        var t2 = now.AddMinutes(-2);
        var segmentJson = JsonDocument.Parse(
            """{"points":[{"seq":1,"lat":10.5,"lon":106.5},{"seq":2,"lat":10.501,"lon":106.501}]}""");
        var checksum = new string('a', 64);

        await using var db = await OpenDbContextAsync();
        var importRow = MissionTelemetryImport.Create(
            graph.TenantId,
            graph.FarmId,
            missionId,
            Guid.NewGuid(),
            "flight-blackbox.csv",
            checksum,
            2,
            segmentJson,
            t1,
            t2,
            graph.ManagerUserId,
            t2,
            Guid.Empty);
        var p1 = MissionTelemetryPoint.Create(
            missionId, 1, t1, 106.500, 10.500, 20m, null, 90m, 5m, 1m, t2);
        var p2 = MissionTelemetryPoint.Create(
            missionId, 2, t2, 106.501, 10.501, 20m, null, 90m, 5m, 1m, t2);

        db.AddRange(importRow, p1, p2);
        await db.SaveChangesAsync();
    }

    protected static HttpRequestMessage CreateSePayIpnRequest(
        string referenceCode,
        decimal amount,
        string secretKey = AgriDroneApiWebFactory.TestSePayIpnSecret,
        string? eventId = null,
        bool includeTransferAmount = true)
    {
        var eid = eventId ?? $"evt-{Guid.NewGuid():N}";
        var txObj = includeTransferAmount
            ? $$"""{"id":"{{eid}}","transaction_status":"APPROVED","transaction_amount":{{amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture)}},"transaction_currency":"VND","transaction_date":"{{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}}"}"""
            : $$"""{"id":"{{eid}}","transaction_status":"APPROVED","transaction_currency":"VND","transaction_date":"{{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}}"}""";

        var json = $$"""
            {
              "notification_type": "ORDER_PAID",
              "event_id": "{{eid}}",
              "order": {
                "order_status": "CAPTURED",
                "order_invoice_number": "{{referenceCode}}",
                "order_currency": "VND"
              },
              "transaction": {{txObj}}
            }
            """;

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/payments/sepay/ipn")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("X-Secret-Key", secretKey);
        return req;
    }

    protected sealed record ReleasedArtifacts(
        Guid AttemptId,
        Guid MissionId,
        Guid BoundaryId,
        Guid MapId,
        Guid BatchId,
        Guid CandidateId,
        Guid PlantProfileId,
        Guid PlantId,
        Guid CountSnapshotId,
        string CountFingerprint,
        Guid ApprovalId,
        string ApprovalFingerprint,
        Guid InvoiceId,
        string InvoiceFingerprint,
        Guid? PublicationId,
        Guid? NotificationId);

    protected async Task<ReleasedArtifacts> SeedOrderPipelineArtifactsAsync(
        ApiGraph graph,
        SurveyOrderStatus targetStatus = SurveyOrderStatus.Completed,
        bool withReleaseProof = true,
        DateTimeOffset? claimDeadlineOverrideUtc = null,
        bool asDraftOnly = false,
        bool isFollowUpDraft = false,
        Guid? existingBaselineMapId = null,
        Guid? existingPlantProfileId = null,
        Guid? existingPlantId = null,
        bool candidateNeedsReview = false,
        string candidateTreeId = "POLE-A01")
    {
        var recordedAt = DateTimeOffset.UtcNow.AddDays(-2);
        var noticeAt = recordedAt.AddHours(1);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph,
            attemptStatus: asDraftOnly ? "PROCESSING" : "ACCEPTED",
            missionStatus: "COMPLETED");

        await using var db = await OpenDbContextAsync();
        var boundary = await db.Set<FarmBoundary>()
            .AsNoTracking()
            .Where(row => row.FarmId == graph.FarmId && row.Status == FarmBoundaryStatus.Approved)
            .OrderByDescending(row => row.VersionNumber)
            .FirstOrDefaultAsync();
        var addBoundary = boundary is null;
        if (boundary is null)
        {
            var polygon = new Polygon(new LinearRing([
                new Coordinate(106.49, 10.49), new Coordinate(106.51, 10.49),
                new Coordinate(106.51, 10.51), new Coordinate(106.49, 10.51),
                new Coordinate(106.49, 10.49)
            ])) { SRID = 4326 };
            boundary = FarmBoundary.CreateDraft(
                graph.TenantId, graph.FarmId, 1, polygon, FarmBoundarySource.SystemManager,
                graph.RequestId, graph.ManagerUserId, recordedAt);
            FarmBoundaryApprovalService.Approve(boundary, null, [], graph.OwnerUserId, "Owner approved boundary", recordedAt);
        }

        var handoffId = Guid.NewGuid();
        var baselinePtrId = existingBaselineMapId;
        FarmBaseMapVersion map;
        if (isFollowUpDraft && baselinePtrId is Guid existingBaseId)
        {
            var existingBase = await db.Set<FarmBaseMapVersion>().AsNoTracking()
                .SingleAsync(row => row.Id == existingBaseId);
            map = FarmBaseMapVersion.CreateFollowUp(
                new FarmBaseMapPublicationContext(
                    graph.OrderId, graph.TenantId, graph.FarmId, existingBase.VersionNumber + 1,
                    sourceMissionId: missionId, farmBoundaryVersionId: boundary.Id, handoffId: handoffId),
                existingBase,
                existingBase,
                recordedAt);
        }
        else
        {
            map = FarmBaseMapVersion.CreateFirstBaseline(
                new FarmBaseMapPublicationContext(
                    graph.OrderId, graph.TenantId, graph.FarmId, 1,
                    sourceMissionId: missionId, farmBoundaryVersionId: boundary.Id, handoffId: handoffId),
                recordedAt);
        }

        if (!asDraftOnly)
        {
            map.ApproveInternal(graph.ManagerUserId, recordedAt);
        }

        var spatial = await db.Set<SpatialPolicy>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == SpatialPolicy.DefaultPolicyId);
        if (spatial is null)
        {
            spatial = SpatialPolicy.CreateDefault(recordedAt.AddHours(-1), graph.AdminUserId);
            db.Add(spatial);
            await db.SaveChangesAsync();
        }
        var modelId = await ScalarSqlAsync<Guid?>(
            "SELECT id FROM mission.ai_model_versions WHERE model_name = 'yolo-dragonfruit' AND version = 'v1' LIMIT 1;");
        if (modelId is null)
        {
            modelId = Guid.NewGuid();
            await ExecuteSqlAsync($$"""
                INSERT INTO mission.ai_model_versions (id, model_name, model_type, version)
                VALUES ('{{modelId}}', 'yolo-dragonfruit', 'PLANT_DETECTION'::system.ai_model_type, 'v1')
                ON CONFLICT DO NOTHING;
                """);
            modelId = await ScalarSqlAsync<Guid>(
                "SELECT id FROM mission.ai_model_versions WHERE model_name = 'yolo-dragonfruit' AND version = 'v1' LIMIT 1;");
        }

        var fp = new string('a', 64);
        var mappingManifest = CaptureInputManifest.Create(
            Guid.NewGuid(), graph.TenantId, graph.FarmId, graph.OrderId, attemptId, missionId,
            fp, 1, 1024L, recordedAt.AddMinutes(-5), $"telemetry={Guid.NewGuid():D}|operation={Guid.NewGuid():D}|sha256={fp}|points=2");
        mappingManifest.MarkApproved(recordedAt.AddMinutes(-3));

        var mappingSnapshot = new MappingProcessingSnapshot(
            1, 0d, 3d, 2.5d, "grid", fp, fp);
        var mappingJob = AiProcessingJob.RecordCompletedMappingRun(
            missionId,
            modelId.Value,
            mappingSnapshot,
            JsonDocument.Parse("{}"),
            JsonDocument.Parse("{}"),
            recordedAt.AddMinutes(-3),
            recordedAt.AddMinutes(-1),
            mappingManifest.Id);

        var inputApproval = CaptureInputApproval.Create(
            Guid.NewGuid(), graph.TenantId, graph.FarmId, graph.OrderId, attemptId, missionId,
            mappingManifest.Id, mappingManifest.ManifestFingerprint, mappingJob.Id,
            graph.ManagerUserId, recordedAt.AddMinutes(-3), "Seeded approved input");

        var batch = MappingCandidateBatch.Create(
            Guid.NewGuid(),
            isFollowUpDraft ? MappingKind.FollowUpSnapshot : MappingKind.FirstBaseline,
            handoffId, graph.TenantId, graph.FarmId, graph.OrderId, missionId, attemptId,
            boundary.Id, map.Id, baselinePtrId, 0, 3, 2.5, mappingJob.Id, fp,
            modelId.Value, "yolo", "grid", "boundary", recordedAt,
            spatial.Id, spatial.PolicyFingerprint,
            spatial.BoundaryToleranceM, spatial.MatchingDistanceThresholdM,
            spatial.RowBearingToleranceDeg, spatial.GridSpacingToleranceM, recordedAt);

        var candUid = Guid.NewGuid();
        var location = new Point(106.50, 10.50) { SRID = 4326 };
        var candidate = MappingCandidate.Create(
            candUid, batch.Id, null, candUid, null, [], location,
            1, 1, candidateNeedsReview ? 0.55m : 0.98m,
            candidateNeedsReview ? "NEEDS_REVIEW" : "Inside", 10m, 1m,
            existingPlantId, existingPlantId.HasValue ? 0.99m : null, recordedAt,
            treeId: candidateTreeId);

        PlantProfile? newProfile = null;
        Plant? newPlant = null;
        var profileId = existingPlantProfileId ?? Guid.NewGuid();
        var plantId = existingPlantId ?? Guid.NewGuid();

        if (!asDraftOnly)
        {
            batch.Approve(graph.ManagerUserId, "Batch approved", recordedAt);
            batch.MarkApplied(recordedAt);
        }

        if (!asDraftOnly && existingPlantProfileId is null)
        {
            newProfile = PlantProfile.Create(profileId, graph.TenantId, graph.FarmId, "POLE-A01", location, map.Id, recordedAt);
            var healthId = await db.Set<HealthLevel>().Where(row => row.Code == "UNKNOWN").Select(row => row.Id).SingleAsync();
            newPlant = Plant.CreateFromFarmMapping(
                plantId, graph.FarmId, "POLE-A01", location, map.Id, 1, 1, null, 1m, healthId, missionId, recordedAt);
            newPlant.LinkPlantProfile(profileId);
        }

        db.AddRange(mappingManifest, mappingJob, inputApproval, map, batch, candidate);
        if (addBoundary) db.Add(boundary);
        if (newProfile is not null) db.Add(newProfile);
        if (newPlant is not null) db.Add(newPlant);
        var order = await db.Set<SurveyOrder>().SingleAsync(row => row.Id == graph.OrderId);
        db.Entry(order).Property(row => row.FarmBoundaryVersionId).CurrentValue = boundary.Id;
        await db.SaveChangesAsync();

        await ExecuteSqlAsync($$"""
            UPDATE survey.capture_attempts
            SET input_approval_reference = '{{inputApproval.Id:D}}',
                processing_job_reference = '{{mappingJob.Id:D}}'
            WHERE id = '{{attemptId}}';
            """);

        if (asDraftOnly)
        {
            return new ReleasedArtifacts(
                attemptId, missionId, boundary.Id, map.Id, batch.Id, candidate.Id,
                profileId, plantId, Guid.Empty, string.Empty, Guid.Empty, string.Empty,
                Guid.Empty, string.Empty, null, null);
        }

        var countId = Guid.NewGuid();
        var item = SurveyOrderPoleCountSnapshotItem.Create(
            Guid.NewGuid(), countId, graph.TenantId, graph.FarmId, batch.Id, candidate.Id, candidate.CandidateId,
            profileId, location, "CreateNew", true, true, effectiveRowIndex: 1, effectiveColumnIndex: 1);
        var countFp = SurveyOrderPoleCountSnapshot.ComputeEvidenceFingerprint(
            graph.TenantId, graph.OrderId, graph.FarmId, missionId, attemptId,
            map.Id, boundary.Id, batch.Id, spatial.PolicyFingerprint, [item]);
        var count = SurveyOrderPoleCountSnapshot.Create(
            countId, graph.OrderId, graph.TenantId, graph.FarmId, missionId, attemptId,
            map.Id, boundary.Id, batch.Id, spatial.Id, countFp, [item], graph.ManagerUserId, recordedAt);

        const string appReason = "Fixture internal approval";
        var appFp = SurveyInternalApprovedResultRevision.ComputeEvidenceFingerprint(
            graph.TenantId, graph.OrderId, graph.FarmId, 1, "MAP", false,
            attemptId, missionId, map.Id, map.Id, boundary.Id, count.Id, batch.Id, null,
            SurveyInternalApprovedResultRevision.DecisionApproved, SurveyInternalApprovedResultRevision.HealthNotAssessed,
            null, graph.ManagerUserId, recordedAt, appReason, null);
        var approval = SurveyInternalApprovedResultRevision.Create(
            Guid.NewGuid(), graph.TenantId, graph.FarmId, graph.OrderId, 1, "MAP", false,
            attemptId, missionId, map.Id, map.Id, boundary.Id, count.Id, batch.Id, null,
            SurveyInternalApprovedResultRevision.DecisionApproved, SurveyInternalApprovedResultRevision.HealthNotAssessed,
            null, graph.ManagerUserId, recordedAt, appReason, appFp).Value;

        var commercial = await db.Set<SurveyOrderCommercialSnapshot>().AsNoTracking()
            .SingleAsync(row => row.SurveyOrderId == graph.OrderId);
        const string invReason = "Fixture invoice";
        var dueAmount = Math.Max(0m, commercial.PricePerPole - commercial.DepositAmount);
        var overpaymentAmount = Math.Max(0m, commercial.DepositAmount - commercial.PricePerPole);
        var invFp = SurveyInvoiceRevision.ComputeEvidenceFingerprint(
            graph.TenantId, graph.OrderId, graph.FarmId, 1, approval.Id, count.Id, 1,
            commercial.PriceVersionId, commercial.PricePerPole, "VND", commercial.BusinessPolicyVersionId,
            commercial.PricePerPole, commercial.DepositAmount, dueAmount, overpaymentAmount, graph.ManagerUserId, recordedAt,
            invReason, null, null, null, null);
        var invoice = SurveyInvoiceRevision.Create(
            Guid.NewGuid(), graph.TenantId, graph.FarmId, graph.OrderId, 1, approval.Id, count.Id, 1,
            commercial.PriceVersionId, commercial.PricePerPole, "VND", commercial.BusinessPolicyVersionId,
            commercial.DepositAmount, graph.ManagerUserId, recordedAt, invReason, invFp).Value;

        db.AddRange(count, approval, invoice);
        await db.SaveChangesAsync();

        var entry = db.Entry(order);
        entry.Property(row => row.Status).CurrentValue = targetStatus;
        entry.Property(row => row.FarmBaseMapVersionId).CurrentValue = map.Id;
        entry.Property(row => row.BaselineMapVersionId).CurrentValue = isFollowUpDraft ? existingBaselineMapId : map.Id;
        entry.Property(row => row.FarmBoundaryVersionId).CurrentValue = boundary.Id;
        entry.Property(row => row.VerifiedPoleCountSnapshotId).CurrentValue = count.Id;
        entry.Property(row => row.VerifiedBillablePoleCount).CurrentValue = 1;
        entry.Property(row => row.CurrentApprovedResultRevisionId).CurrentValue = approval.Id;
        entry.Property(row => row.CurrentInvoiceRevisionId).CurrentValue = invoice.Id;
        await db.SaveChangesAsync();

        Guid? pubId = null;
        Guid? notifId = null;
        if (withReleaseProof)
        {
            var deadline = claimDeadlineOverrideUtc ?? DateTimeOffset.UtcNow.AddDays(7);
            var notice = Notification.ForV3SurveyRelease(graph.OwnerUserId, graph.TenantId, graph.FarmId, graph.OrderId, noticeAt);
            db.Add(notice);
            await db.SaveChangesAsync();
            notifId = notice.Id;
            var proof = new V3ResultReleaseProof(
                graph.OrderId, graph.TenantId, graph.FarmId, Guid.NewGuid(), 1, null, false, false,
                false, null, approval.Id, appFp, invoice.Id, invFp,
                "MAP", false, map.Id, map.Id, null, commercial.PricePerPole, "VND",
                recordedAt, noticeAt, noticeAt, noticeAt, Guid.NewGuid(), deadline, notice.Id);
            var outcome = new EvaluateSurveySettlementReleaseResult(
                SurveySettlementReleaseOutcome.Released, graph.OrderId, ReleaseProof: proof);
            await new V3SurveyReleaseStore(db).InsertAsync(outcome, notice.Id, [], CancellationToken.None);
            pubId = proof.PublicationId;

            if (targetStatus == SurveyOrderStatus.Completed)
            {
                await ExecuteSqlAsync($$"""
                    UPDATE farm.farm_base_map_versions
                    SET status = 'PUBLISHED'::system.farm_base_map_status,
                        is_baseline = TRUE,
                        baseline_map_version_id = '{{map.Id}}',
                        published_by = '{{graph.AdminUserId}}',
                        published_at = '{{noticeAt:O}}'
                    WHERE id = '{{map.Id}}';
                    """);
            }
        }

        return new ReleasedArtifacts(
            attemptId, missionId, boundary.Id, map.Id, batch.Id, candidate.Id,
            profileId, plantId, count.Id, countFp, approval.Id, appFp, invoice.Id, invFp,
            pubId, notifId);
    }

    protected async Task DispatchLatestOutboxReleaseEvaluationAsync(Guid orderId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AgriDroneSchemaDbContext>();
        var serializer = scope.ServiceProvider.GetRequiredService<IIntegrationMessageSerializer>();
        var coordinator = scope.ServiceProvider.GetRequiredService<ISurveySettlementReleaseCoordinator>();

        var messages = await db.Set<OutboxMessage>()
            .AsNoTracking()
            .Where(m => m.EventType == IntegrationEventTypes.SurveyReleaseEvaluationRequestedV1)
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync();

        foreach (var message in messages)
        {
            var json = Encoding.UTF8.GetString(message.Body);
            if (!json.Contains(orderId.ToString("D"), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var envelope = serializer.Deserialize<SurveyReleaseEvaluationRequestedV1>(message.Body)!;
            var payload = envelope.Payload;
            var triggerSource = Enum.Parse<SurveyReleaseTriggerSource>(payload.TriggerSource);
            var outcome = await coordinator.EvaluateAndReleaseAsync(
                new EvaluateSurveySettlementReleaseRequest(
                    OrderId: payload.OrderId,
                    TriggerSource: triggerSource,
                    CorrelationId: envelope.CorrelationId,
                    OperationId: payload.OperationId,
                    PayloadFingerprint: payload.PayloadFingerprint,
                    TriggerActorId: payload.TriggerActorId,
                    ExpectedTenantId: payload.TenantId,
                    ExpectedOrderVersion: payload.ExpectedOrderVersion,
                    ExpectedApprovedResultRevisionId: payload.ExpectedApprovedResultRevisionId,
                    ExpectedApprovedResultFingerprint: payload.ExpectedApprovedResultFingerprint,
                    ExpectedCountSnapshotId: payload.ExpectedCountSnapshotId,
                    ExpectedCountSnapshotFingerprint: payload.ExpectedCountSnapshotFingerprint,
                    ExpectedInvoiceRevisionId: payload.ExpectedInvoiceRevisionId,
                    ExpectedInvoiceRevisionNumber: payload.ExpectedInvoiceRevisionNumber,
                    ExpectedInvoiceFingerprint: payload.ExpectedInvoiceFingerprint,
                    ExpectedCommercialPolicyVersionId: payload.ExpectedCommercialPolicyVersionId,
                    ExpectedSurveyServicePriceId: payload.ExpectedSurveyServicePriceId,
                    ExpectedPricePerPole: payload.ExpectedPricePerPole,
                    ExpectedCurrency: payload.ExpectedCurrency,
                    TriggerPaymentId: payload.TriggerPaymentId,
                    TriggerFundingReceiptId: payload.TriggerFundingReceiptId,
                    ExpectedFarmId: payload.FarmId),
                CancellationToken.None);
            Assert.Equal(SurveySettlementReleaseOutcome.Released, outcome.Outcome);
            return;
        }

        throw new InvalidOperationException($"No SurveyReleaseEvaluationRequestedV1 outbox message found for order {orderId}.");
    }

    protected static string UpperSnake(string pascal)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < pascal.Length; i++)
        {
            var ch = pascal[i];
            if (char.IsUpper(ch) && i > 0)
            {
                sb.Append('_');
            }
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }
}
