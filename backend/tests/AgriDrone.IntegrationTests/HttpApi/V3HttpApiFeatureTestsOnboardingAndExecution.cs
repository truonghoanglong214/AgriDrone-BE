using System.Net;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// HTTP controller integration tests covering BM04 Features F-01 through F-07
/// (TC-F01-A01 through TC-F07-A02).
/// </summary>
[Collection(HttpApiTestCollection.Name)]
public sealed class V3HttpApiFeatureTestsOnboardingAndExecution(AgriDroneApiWebFactory factory)
    : ApiHttpTestBase(factory)
{
    [Fact(DisplayName = "TC-F01-A01: Anonymous public V3 intake rejects invalid body without persisting")]
    [Trait("TestCase", "TC-F01-A01")]
    public async Task TcF01A01PublicIntakeRejectsInvalidBodyWithoutPersisting()
    {
        var adminId = Guid.NewGuid();
        await EnsureFullActivationBundleAsync(adminId);
        using var anon = CreateAnonymousClient();
        var idemKey = $"f01-a01-{Guid.NewGuid():N}";

        var payload = new
        {
            surveyServiceId = Guid.NewGuid(),
            tenantCode = "NEWFARM01",
            tenantName = "New Farm Tenant",
            applicantName = "Test Applicant",
            applicantEmail = "applicant@test.local",
            applicantPhone = "",
            farmName = "Invalid Orchard",
            farmAddress = "Binh Thuan",
            approximateAreaHa = 10.0m,
            longitude = 108.07,
            latitude = 11.09,
            estimatedPoleCount = 100
        };

        using var response = await PostJsonAsync(
            anon,
            "/api/v3/public/survey-requests",
            payload,
            new Dictionary<string, string> { ["Idempotency-Key"] = idemKey });

        Assert.True(
            response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity,
            $"Expected 400 or 422, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

        var count = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.survey_requests WHERE idempotency_key = @k;",
            ("k", idemKey));
        Assert.Equal(0L, count);
    }

    [Fact(DisplayName = "TC-F01-A02: Public tracking with invalid token returns 404 without PII leak")]
    [Trait("TestCase", "TC-F01-A02")]
    public async Task TcF01A02PublicTrackingWithInvalidTokenReturns404WithoutLeak()
    {
        using var anon = CreateAnonymousClient();
        using var response = await PostJsonAsync(
            anon,
            "/api/v3/public/survey-requests/track",
            new { trackingToken = "trk_invalid_token_1234567890" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("applicantPhone", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("applicantEmail", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("farmName", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "TC-F02-A01: V3 approval with stale ExpectedVersion returns 409 and provisions once")]
    [Trait("TestCase", "TC-F02-A01")]
    public async Task TcF02A01ApprovalWithStaleExpectedVersionReturns409AndProvisionsOnce()
    {
        var graph = await SeedOrderGraphAsync(serviceCode: "COMBO");
        await EnsureFullActivationBundleAsync(graph.AdminUserId);
        var newReqId = Guid.NewGuid();
        await ExecuteSqlAsync($$"""
            INSERT INTO survey.survey_requests
              (id, request_number, kind, survey_service_id, caller_scope, idempotency_key,
               tenant_code, tenant_name, applicant_name, applicant_email, applicant_phone, farm_name, farm_address,
               approximate_area_ha, map_location, status)
            VALUES
              ('{{newReqId}}', '{{($"REQ-{newReqId:N}")[..15]}}', 'NEW_CUSTOMER', '{{graph.ServiceId}}',
               'anon:f02a01', '{{($"IDEM-{newReqId:N}")[..15]}}', '{{($"TC-{newReqId:N}")[..12]}}', 'New Orchard Tenant',
               'New Owner', 'newowner@test.local', '0901111222',
               'Fresh Orchard', 'Ham Thuan Nam', 5.5, ST_SetSRID(ST_MakePoint(108.0, 11.0), 4326), 'UNDER_REVIEW');
            """);

        var reqVer = await GetVersionAsync("survey.survey_requests", newReqId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        var approveBody = new Dictionary<string, object?>
        {
            ["selectedSystemManagerProfileId"] = graph.ManagerProfileId,
            ["reason"] = "Checklist passed",
            ["expectedVersion"] = reqVer,
            ["checklist"] = new Dictionary<string, object?>
            {
                ["contact-valid"] = true,
                ["dragon-fruit-farm-confirmed"] = true,
                ["service-area-supported"] = true,
                ["candidate-location-sufficient"] = true,
                ["notes"] = "Verified"
            }
        };

        using var firstApprove = await PostJsonAsync(
            admin,
            $"/api/v3/system-admin/survey-requests/{newReqId}/approve",
            approveBody,
            new Dictionary<string, string> { ["Idempotency-Key"] = $"app-1-{Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.OK, firstApprove.StatusCode);

        using var staleApprove = await PostJsonAsync(
            admin,
            $"/api/v3/system-admin/survey-requests/{newReqId}/approve",
            approveBody,
            new Dictionary<string, string> { ["Idempotency-Key"] = $"app-2-{Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Conflict, staleApprove.StatusCode);

        var orderCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.survey_orders WHERE survey_request_id = @id;",
            ("id", newReqId));
        Assert.Equal(1L, orderCount);
    }

    [Fact(DisplayName = "TC-F02-A02: Non-admin roles receive 403/401 on V3 approval endpoint")]
    [Trait("TestCase", "TC-F02-A02")]
    public async Task TcF02A02NonAdminRolesCannotApproveV3Request()
    {
        var graph = await SeedOrderGraphAsync();
        var reqId = Guid.NewGuid();
        await ExecuteSqlAsync($$"""
            INSERT INTO survey.survey_requests
              (id, request_number, kind, survey_service_id, caller_scope, idempotency_key,
               tenant_code, tenant_name, applicant_name, applicant_email, applicant_phone, farm_name, farm_address,
               approximate_area_ha, map_location, status)
            VALUES
              ('{{reqId}}', '{{($"REQ-{reqId:N}")[..15]}}', 'NEW_CUSTOMER', '{{graph.ServiceId}}',
               'anon:f02a02', '{{($"IDEM-{reqId:N}")[..15]}}', '{{($"TC-{reqId:N}")[..12]}}', 'Orchard Tenant 2',
               'Owner', 'owner2@test.local', '0902222333',
               'Orchard 2', 'Binh Thuan', 2.0, ST_SetSRID(ST_MakePoint(108.0, 11.0), 4326), 'UNDER_REVIEW');
            """);

        var reqVer = await GetVersionAsync("survey.survey_requests", reqId);
        var body = new Dictionary<string, object?>
        {
            ["selectedSystemManagerProfileId"] = graph.ManagerProfileId,
            ["reason"] = "Attempt",
            ["expectedVersion"] = reqVer,
            ["checklist"] = new Dictionary<string, object?>
            {
                ["contact-valid"] = true,
                ["dragon-fruit-farm-confirmed"] = true,
                ["service-area-supported"] = true,
                ["candidate-location-sufficient"] = true
            }
        };
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = $"k-{Guid.NewGuid():N}" };

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var ownerResp = await PostJsonAsync(owner, $"/api/v3/system-admin/survey-requests/{reqId}/approve", body, headers);
        Assert.Equal(HttpStatusCode.Forbidden, ownerResp.StatusCode);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var managerResp = await PostJsonAsync(manager, $"/api/v3/system-admin/survey-requests/{reqId}/approve", body, headers);
        Assert.Equal(HttpStatusCode.Forbidden, managerResp.StatusCode);

        using var anon = CreateAnonymousClient();
        using var anonResp = await PostJsonAsync(anon, $"/api/v3/system-admin/survey-requests/{reqId}/approve", body, headers);
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_requests WHERE id = @id;", ("id", reqId));
        Assert.Equal("UNDER_REVIEW", status);
    }

    [Fact(DisplayName = "TC-F03-A01: Owner cannot confirm a superseded capture appointment")]
    [Trait("TestCase", "TC-F03-A01")]
    public async Task TcF03A01OwnerCannotConfirmSupersededAppointment()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: false);

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        var orderVersion0 = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appVersion0 = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);
        using var reschedResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/capture-appointments/{graph.AppointmentId}/request-reschedule",
            new { reason = "Need another date", expectedOrderVersion = orderVersion0, expectedAppointmentVersion = appVersion0 });
        Assert.Equal(HttpStatusCode.OK, reschedResp.StatusCode);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        var orderVersion = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appVersion = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);

        using var reProposeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-appointments",
            new
            {
                scheduledDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)),
                expectedOrderVersion = orderVersion,
                expectedCurrentAppointmentId = graph.AppointmentId,
                expectedCurrentAppointmentVersion = appVersion
            });
        Assert.Equal(HttpStatusCode.Created, reProposeResp.StatusCode);

        var latestOrderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        using var confirmOldResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/capture-appointments/{graph.AppointmentId}/confirm",
            new { expectedOrderVersion = latestOrderVer, expectedAppointmentVersion = appVersion });

        Assert.Equal(HttpStatusCode.Conflict, confirmOldResp.StatusCode);
    }

    [Fact(DisplayName = "TC-F03-A02: Foreign tenant owner cannot confirm another tenant appointment")]
    [Trait("TestCase", "TC-F03-A02")]
    public async Task TcF03A02ForeignTenantOwnerCannotConfirmAppointment()
    {
        var tenantA = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: false);
        var tenantB = await SeedOrderGraphAsync(reuseAdminUserId: tenantA.AdminUserId);

        var orderVerA = await GetVersionAsync("survey.survey_orders", tenantA.OrderId);
        var appVerA = await GetVersionAsync("survey.survey_appointments", tenantA.AppointmentId);
        using var foreignOwner = CreateOwnerClient(tenantB.OwnerUserId, tenantB.TenantId, tenantB.OwnerMembershipId);
        using var response = await PostJsonAsync(
            foreignOwner,
            $"/api/v3/tenant-owner/survey-orders/{tenantA.OrderId}/capture-appointments/{tenantA.AppointmentId}/confirm",
            new { expectedOrderVersion = orderVerA, expectedAppointmentVersion = appVerA });

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
        var status = await ScalarSqlAsync<string>(
            "SELECT status::text FROM survey.survey_appointments WHERE id = @id;",
            ("id", tenantA.AppointmentId));
        Assert.Equal("PROPOSED", status);
    }

    [Fact(DisplayName = "TC-F04-A01: Capture start returns 409 when deposit unpaid or drone in maintenance")]
    [Trait("TestCase", "TC-F04-A01")]
    public async Task TcF04A01StartCaptureRejectedWhenUnpaidOrDroneMaintenance()
    {
        var unpaidGraph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingDeposit,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: true);
        var (unpaidAttemptId, unpaidMissionId) = await SeedPreparedAttemptAsync(unpaidGraph);

        var unpaidOrderVer = await GetVersionAsync("survey.survey_orders", unpaidGraph.OrderId);
        var unpaidAttemptVer = await GetVersionAsync("survey.capture_attempts", unpaidAttemptId);

        using var mgrUnpaid = CreateManagerClient(unpaidGraph.ManagerUserId);
        using var unpaidResp = await PostJsonAsync(
            mgrUnpaid,
            $"/api/v3/system-manager/survey-orders/{unpaidGraph.OrderId}/capture-attempts/{unpaidAttemptId}/start",
            new
            {
                missionId = unpaidMissionId,
                expectedOrderVersion = unpaidOrderVer,
                expectedAttemptVersion = unpaidAttemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('1', 64)
            });
        Assert.Equal(HttpStatusCode.Conflict, unpaidResp.StatusCode);

        var maintGraph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: true,
            reuseAdminUserId: unpaidGraph.AdminUserId);
        var (maintAttemptId, maintMissionId) = await SeedPreparedAttemptAsync(maintGraph);
        await ExecuteSqlAsync(
            "UPDATE mission.drones SET status = 'MAINTENANCE'::system.drone_status WHERE id = @id;",
            ("id", maintGraph.DroneId));

        var maintOrderVer = await GetVersionAsync("survey.survey_orders", maintGraph.OrderId);
        var maintAttemptVer = await GetVersionAsync("survey.capture_attempts", maintAttemptId);
        using var mgrMaint = CreateManagerClient(maintGraph.ManagerUserId);
        using var maintResp = await PostJsonAsync(
            mgrMaint,
            $"/api/v3/system-manager/survey-orders/{maintGraph.OrderId}/capture-attempts/{maintAttemptId}/start",
            new
            {
                missionId = maintMissionId,
                expectedOrderVersion = maintOrderVer,
                expectedAttemptVersion = maintAttemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('2', 64)
            });
        Assert.Equal(HttpStatusCode.Conflict, maintResp.StatusCode);
    }

    [Fact(DisplayName = "TC-F04-A02: TenantOwner or revoked SystemManager cannot start capture or reject quality")]
    [Trait("TestCase", "TC-F04-A02")]
    public async Task TcF04A02OwnerAndRevokedManagerRejectedOnStartAndRejectQuality()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            isAssignedManager: false);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(graph);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        var startBody = new
        {
            missionId,
            expectedOrderVersion = orderVer,
            expectedAttemptVersion = attemptVer,
            operationId = Guid.NewGuid(),
            payloadFingerprint = new string('3', 64)
        };
        var rejectBody = new
        {
            expectedOrderVersion = orderVer,
            expectedAttemptVersion = attemptVer,
            operationId = Guid.NewGuid(),
            payloadFingerprint = new string('4', 64),
            reason = "Blurry",
            technicalQualityEvidence = "evidence-blur"
        };

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var ownerStart = await PostJsonAsync(owner, $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/start", startBody);
        using var ownerReject = await PostJsonAsync(owner, $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/reject-quality", rejectBody);
        Assert.Equal(HttpStatusCode.Forbidden, ownerStart.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, ownerReject.StatusCode);

        using var revokedMgr = CreateManagerClient(graph.ManagerUserId);
        using var mgrStart = await PostJsonAsync(revokedMgr, $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/start", startBody);
        using var mgrReject = await PostJsonAsync(revokedMgr, $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/reject-quality", rejectBody);
        Assert.True(mgrStart.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict);
        Assert.True(mgrReject.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict);
    }

    [Fact(DisplayName = "TC-F05-A01: Input manifest freeze fails when media object missing or SHA-256 mismatch")]
    [Trait("TestCase", "TC-F05-A01")]
    public async Task TcF05A01ManifestFreezeFailsWhenObjectMissingOrChecksumMismatch()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Capturing);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "AWAITING_UPLOAD", missionStatus: "FLIGHT_COMPLETED");

        var bytes = "fake-drone-image-payload"u8.ToArray();
        _ = await SeedMissionMediaAsync(graph, missionId, bytes, uploadToFakeStorage: false, fileName: "MISSING.JPG");
        _ = await SeedMissionMediaAsync(
            graph, missionId, bytes, uploadToFakeStorage: true, overrideSha256: new string('f', 64), fileName: "BAD_SHA.JPG");

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var freezeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/input-manifest/freeze",
            new
            {
                missionId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('5', 64)
            });

        Assert.True(freezeResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
        var manifestCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.capture_input_manifests WHERE capture_attempt_id = @id;",
            ("id", attemptId));
        Assert.Equal(0L, manifestCount);
    }

    [Fact(DisplayName = "TC-F05-A02: TenantOwner receives 403 opening multipart upload session")]
    [Trait("TestCase", "TC-F05-A02")]
    public async Task TcF05A02TenantOwnerCannotOpenMultipartUploadSession()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Capturing);
        var (_, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "IN_FLIGHT", missionStatus: "IN_FLIGHT");

        var missionVer = await GetVersionAsync("mission.drone_missions", missionId);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var resp = await PostJsonAsync(
            owner,
            $"/api/missions/{missionId}/farms/{graph.FarmId}/media/multipart-upload-sessions",
            new
            {
                fileName = "DJI_001.JPG",
                mimeType = "image/jpeg",
                mediaType = "IMAGE",
                fileSizeBytes = 10_000_000L,
                sha256Checksum = new string('a', 64),
                expectedMissionVersion = missionVer
            },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("D") });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact(DisplayName = "TC-F06-A01: Disease capture attempt rejected for MAP-only order")]
    [Trait("TestCase", "TC-F06-A01")]
    public async Task TcF06A01DiseaseCaptureRejectedForMapOnlyOrder()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            serviceCode: "MAP");
        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        using var manager = CreateManagerClient(graph.ManagerUserId);

        using var resp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/disease-capture-attempts",
            new
            {
                droneId = graph.DroneId,
                expectedOrderVersion = orderVer,
                operationId = Guid.NewGuid(),
                scheduledDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2))
            });

        Assert.True(resp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
    }

    [Fact(DisplayName = "TC-F06-A02: Disease detection endpoints reject TenantOwner (403) and anonymous (401)")]
    [Trait("TestCase", "TC-F06-A02")]
    public async Task TcF06A02DiseaseDetectionClosedToOwnerAndAnonymous()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing, serviceCode: "COMBO");
        var (_, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "PROCESSING", missionStatus: "COMPLETED");

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var ownerPost = await PostJsonAsync(owner, $"/api/missions/{missionId}/farms/{graph.FarmId}/disease-detect", new { });
        using var ownerGet = await owner.GetAsync($"/api/missions/{missionId}/farms/{graph.FarmId}/disease-detect/jobs/latest");
        Assert.Equal(HttpStatusCode.Forbidden, ownerPost.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, ownerGet.StatusCode);

        using var anon = CreateAnonymousClient();
        using var anonPost = await PostJsonAsync(anon, $"/api/missions/{missionId}/farms/{graph.FarmId}/disease-detect", new { });
        using var anonGet = await anon.GetAsync($"/api/missions/{missionId}/farms/{graph.FarmId}/disease-detect/jobs/latest");
        Assert.Equal(HttpStatusCode.Unauthorized, anonPost.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonGet.StatusCode);
    }

    [Fact(DisplayName = "TC-F07-A01: Base-map draft internal approval fails when candidates unresolved")]
    [Trait("TestCase", "TC-F07-A01")]
    public async Task TcF07A01ApproveInternalRefusedWithUnresolvedCandidates()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing, serviceCode: "MAP");
        var draft = await SeedOrderPipelineArtifactsAsync(graph, asDraftOnly: true, candidateNeedsReview: true);
        using var manager = CreateManagerClient(graph.ManagerUserId);

        using var validateResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/validate");
        Assert.Equal(HttpStatusCode.OK, validateResp.StatusCode);
        using var valJson = await ReadJsonAsync(validateResp);
        Assert.False(valJson.RootElement.GetProperty("isValid").GetBoolean());

        using var approveResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/approve-internal");
        Assert.True(approveResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);

        var draftStatus = await ScalarSqlAsync<string>(
            "SELECT status::text FROM farm.farm_base_map_versions WHERE id = @id;",
            ("id", draft.MapId));
        Assert.Equal("DRAFT", draftStatus);
    }

    [Fact(DisplayName = "TC-F07-A02: TenantOwner receives 403 on base-map draft auto-match and internal approval")]
    [Trait("TestCase", "TC-F07-A02")]
    public async Task TcF07A02TenantOwnerCannotAutoMatchOrApproveBaseMapDraft()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing, serviceCode: "MAP");
        var draft = await SeedOrderPipelineArtifactsAsync(graph, asDraftOnly: true, candidateNeedsReview: true);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);

        using var matchResp = await PostJsonAsync(
            owner,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/candidates/auto-match");
        using var approveResp = await PostJsonAsync(
            owner,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/approve-internal");

        Assert.Equal(HttpStatusCode.Forbidden, matchResp.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, approveResp.StatusCode);
    }
}
