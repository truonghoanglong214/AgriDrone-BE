using System.Net;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// HTTP controller state transition tests covering TR-01 through TR-15
/// (TC-TR01 through TC-TR15, including forbidden transitions TR-04, TR-09, TR-11).
/// </summary>
[Collection(HttpApiTestCollection.Name)]
public sealed class V3HttpApiStateTransitionTestsIntakeToFlight(AgriDroneApiWebFactory factory)
    : ApiHttpTestBase(factory)
{
    private async Task<Guid> SeedSubmittedOrUnderReviewRequestAsync(ApiGraph graph, string status)
    {
        var requestId = Guid.NewGuid();
        await ExecuteSqlAsync($$"""
            INSERT INTO survey.survey_requests
              (id, request_number, kind, survey_service_id, caller_scope, idempotency_key,
               tenant_code, tenant_name, applicant_name, applicant_email, applicant_phone, farm_name, farm_address,
               approximate_area_ha, map_location, status)
            VALUES
              ('{{requestId}}', '{{($"REQ-{requestId:N}")[..15]}}', 'NEW_CUSTOMER', '{{graph.ServiceId}}',
               'anon:{{requestId:N}}', '{{($"IDEM-{requestId:N}")[..15]}}',
               '{{($"TC-{requestId:N}")[..12]}}', 'Orchard Tenant',
               'Applicant', 'app-{{requestId:N}}@test.local', '0903334445', 'Orchard', 'Binh Thuan',
               3.0, ST_SetSRID(ST_MakePoint(108.0, 11.0), 4326), '{{status}}');
            """);
        return requestId;
    }

    [Fact(DisplayName = "TC-TR01: SurveyRequest Submitted -> UnderReview")]
    [Trait("TestCase", "TC-TR01")]
    public async Task TcTr01SurveyRequestSubmittedToUnderReview()
    {
        var graph = await SeedOrderGraphAsync();
        var requestId = await SeedSubmittedOrUnderReviewRequestAsync(graph, "SUBMITTED");

        var reqVer = await GetVersionAsync("survey.survey_requests", requestId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        using var resp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-requests/{requestId}/start-review",
            new { expectedVersion = reqVer });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_requests WHERE id = @id;", ("id", requestId));
        var version = await GetVersionAsync("survey.survey_requests", requestId);
        Assert.Equal("UNDER_REVIEW", status);
        Assert.NotEqual(reqVer, version);
    }

    [Fact(DisplayName = "TC-TR02: SurveyRequest UnderReview -> Approved provisions Tenant/Farm/Order once")]
    [Trait("TestCase", "TC-TR02")]
    public async Task TcTr02SurveyRequestUnderReviewToApproved()
    {
        var graph = await SeedOrderGraphAsync();
        await EnsureFullActivationBundleAsync(graph.AdminUserId);
        var requestId = await SeedSubmittedOrUnderReviewRequestAsync(graph, "UNDER_REVIEW");

        var reqVer = await GetVersionAsync("survey.survey_requests", requestId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        using var resp = await PostJsonAsync(
            admin,
            $"/api/v3/system-admin/survey-requests/{requestId}/approve",
            new Dictionary<string, object?>
            {
                ["selectedSystemManagerProfileId"] = graph.ManagerProfileId,
                ["reason"] = "Valid farm and contact",
                ["expectedVersion"] = reqVer,
                ["checklist"] = new Dictionary<string, object?>
                {
                    ["contact-valid"] = true,
                    ["dragon-fruit-farm-confirmed"] = true,
                    ["service-area-supported"] = true,
                    ["candidate-location-sufficient"] = true
                }
            },
            new Dictionary<string, string> { ["Idempotency-Key"] = $"tr02-{Guid.NewGuid():N}" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_requests WHERE id = @id;", ("id", requestId));
        var orderCount = await ScalarSqlAsync<long>("SELECT COUNT(*) FROM survey.survey_orders WHERE survey_request_id = @id;", ("id", requestId));
        Assert.Equal("APPROVED", status);
        Assert.Equal(1L, orderCount);
    }

    [Fact(DisplayName = "TC-TR03: SurveyRequest UnderReview -> Rejected requires non-empty reason")]
    [Trait("TestCase", "TC-TR03")]
    public async Task TcTr03SurveyRequestUnderReviewToRejected()
    {
        var graph = await SeedOrderGraphAsync();
        var requestId = await SeedSubmittedOrUnderReviewRequestAsync(graph, "UNDER_REVIEW");
        using var admin = CreateAdminClient(graph.AdminUserId);

        var checklist = new Dictionary<string, object?>
        {
            ["contact-valid"] = true,
            ["dragon-fruit-farm-confirmed"] = true,
            ["service-area-supported"] = false,
            ["candidate-location-sufficient"] = true
        };

        var reqVer = await GetVersionAsync("survey.survey_requests", requestId);
        using var emptyResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-requests/{requestId}/reject",
            new { reason = "", checklist, expectedVersion = reqVer });
        Assert.True(emptyResp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);

        using var validResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-requests/{requestId}/reject",
            new { reason = "Outside service area", checklist, expectedVersion = reqVer });
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_requests WHERE id = @id;", ("id", requestId));
        Assert.Equal("REJECTED", status);
    }

    [Fact(DisplayName = "TC-TR04: SurveyRequest Approved -> Rejected [FORBIDDEN - HTTP 409]")]
    [Trait("TestCase", "TC-TR04")]
    public async Task TcTr04SurveyRequestApprovedCannotBeRejected()
    {
        var graph = await SeedOrderGraphAsync();
        var requestId = await SeedSubmittedOrUnderReviewRequestAsync(graph, "APPROVED");
        using var admin = CreateAdminClient(graph.AdminUserId);

        var reqVer = await GetVersionAsync("survey.survey_requests", requestId);
        using var resp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-requests/{requestId}/reject",
            new
            {
                reason = "Cannot reject approved",
                checklist = new Dictionary<string, object?>
                {
                    ["contact-valid"] = true,
                    ["dragon-fruit-farm-confirmed"] = true,
                    ["service-area-supported"] = true,
                    ["candidate-location-sufficient"] = true
                },
                expectedVersion = reqVer
            });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_requests WHERE id = @id;", ("id", requestId));
        Assert.Equal("APPROVED", status);
    }

    [Fact(DisplayName = "TC-TR05: SurveyAppointment Proposed -> Confirmed")]
    [Trait("TestCase", "TC-TR05")]
    public async Task TcTr05AppointmentProposedToConfirmed()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: false);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appVer = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var resp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/capture-appointments/{graph.AppointmentId}/confirm",
            new { expectedOrderVersion = orderVer, expectedAppointmentVersion = appVer });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_appointments WHERE id = @id;", ("id", graph.AppointmentId));
        Assert.Equal("CONFIRMED", status);
    }

    [Fact(DisplayName = "TC-TR06: SurveyAppointment Proposed -> Superseded on reschedule + re-propose")]
    [Trait("TestCase", "TC-TR06")]
    public async Task TcTr06AppointmentProposedToSupersededOnReschedule()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: false);

        var initOrderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var initAppVer = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var reschedResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/capture-appointments/{graph.AppointmentId}/request-reschedule",
            new { reason = "Rain forecast", expectedOrderVersion = initOrderVer, expectedAppointmentVersion = initAppVer });
        Assert.Equal(HttpStatusCode.OK, reschedResp.StatusCode);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appVer = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var proposeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-appointments",
            new
            {
                scheduledDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(4)),
                expectedOrderVersion = orderVer,
                expectedCurrentAppointmentId = graph.AppointmentId,
                expectedCurrentAppointmentVersion = appVer
            });
        Assert.Equal(HttpStatusCode.Created, proposeResp.StatusCode);

        var oldStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_appointments WHERE id = @id;", ("id", graph.AppointmentId));
        var newProposedCount = await ScalarSqlAsync<long>("SELECT COUNT(*) FROM survey.survey_appointments WHERE survey_order_id = @id AND status = 'PROPOSED';", ("id", graph.OrderId));
        Assert.Equal("SUPERSEDED", oldStatus);
        Assert.Equal(1L, newProposedCount);
    }

    [Fact(DisplayName = "TC-TR07: SurveyOrder AwaitingAppointment -> AwaitingDeposit when appointment confirmed")]
    [Trait("TestCase", "TC-TR07")]
    public async Task TcTr07OrderMovesToAwaitingDepositOnAppointmentConfirm()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            isSatisfiedDeposit: false,
            hasConfirmedAppointment: false);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appVer = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var confirmResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/capture-appointments/{graph.AppointmentId}/confirm",
            new { expectedOrderVersion = orderVer, expectedAppointmentVersion = appVer });
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);

        using var getOrderResp = await owner.GetAsync($"/api/v3/tenant-owner/survey-orders/{graph.OrderId}");
        Assert.Equal(HttpStatusCode.OK, getOrderResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        Assert.Equal("AWAITING_DEPOSIT", status);
    }

    [Fact(DisplayName = "TC-TR08: SurveyOrder AwaitingDeposit -> ReadyForCapture on valid SePay IPN")]
    [Trait("TestCase", "TC-TR08")]
    public async Task TcTr08OrderAwaitingDepositToReadyForCaptureOnSepayIpn()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingDeposit,
            isSatisfiedDeposit: false);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var checkoutResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/deposit-checkouts",
            new { expectedOrderVersion = orderVer });
        Assert.Equal(HttpStatusCode.Created, checkoutResp.StatusCode);
        using var checkoutJson = await ReadJsonAsync(checkoutResp);
        var providerRef = checkoutJson.RootElement.GetProperty("providerReference").GetString()!;

        using var anon = CreateAnonymousClient();
        using var ipnReq = CreateSePayIpnRequest(providerRef, 100_000m);
        using var ipnResp = await anon.SendAsync(ipnReq);
        Assert.Equal(HttpStatusCode.OK, ipnResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        Assert.Equal("READY_FOR_CAPTURE", status);
    }

    [Fact(DisplayName = "TC-TR09: SurveyOrder AwaitingDeposit -> Capturing without deposit [FORBIDDEN - HTTP 409]")]
    [Trait("TestCase", "TC-TR09")]
    public async Task TcTr09OrderCannotCaptureWithoutDeposit()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingDeposit,
            isSatisfiedDeposit: false);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(graph);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var resp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/start",
            new
            {
                missionId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('9', 64)
            });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var orderStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        Assert.Equal("AWAITING_DEPOSIT", orderStatus);
    }

    [Fact(DisplayName = "TC-TR10: DroneMission Scheduled -> InFlight with passing preflight")]
    [Trait("TestCase", "TC-TR10")]
    public async Task TcTr10DroneMissionScheduledToInFlight()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.ReadyForCapture);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(graph, attemptStatus: "PREFLIGHT_READY", missionStatus: "SCHEDULED", preflightPassed: true);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var resp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/start",
            new
            {
                missionId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('a', 64)
            });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var missionStatus = await ScalarSqlAsync<string>("SELECT status::text FROM mission.drone_missions WHERE id = @id;", ("id", missionId));
        var attemptStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.capture_attempts WHERE id = @id;", ("id", attemptId));
        Assert.Equal("IN_FLIGHT", missionStatus);
        Assert.Equal("IN_FLIGHT", attemptStatus);
    }

    [Fact(DisplayName = "TC-TR11: DroneMission Scheduled -> InFlight without checklist [FORBIDDEN - HTTP 409]")]
    [Trait("TestCase", "TC-TR11")]
    public async Task TcTr11DroneMissionCannotStartAfterPreflightFailed()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.ReadyForCapture);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "PLANNED", missionStatus: "SCHEDULED", preflightPassed: false);

        var initOrderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var initAttemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        var initAppVer = await GetVersionAsync("survey.survey_appointments", graph.AppointmentId);
        var initMissionVer = await GetVersionAsync("mission.drone_missions", missionId);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var failResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/preflight-failed",
            new
            {
                appointmentId = graph.AppointmentId,
                expectedOrderVersion = initOrderVer,
                expectedAttemptVersion = initAttemptVer,
                expectedAppointmentVersion = initAppVer,
                expectedMissionVersion = initMissionVer,
                operationId = Guid.NewGuid(),
                reason = "IMU compass calibration failed"
            });
        Assert.Equal(HttpStatusCode.OK, failResp.StatusCode);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var startResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/start",
            new
            {
                missionId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('b', 64)
            });

        Assert.Equal(HttpStatusCode.Conflict, startResp.StatusCode);
    }

    [Fact(DisplayName = "TC-TR12: DroneMission InFlight -> FlightCompleted")]
    [Trait("TestCase", "TC-TR12")]
    public async Task TcTr12DroneMissionInFlightToFlightCompleted()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Capturing);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "IN_FLIGHT", missionStatus: "IN_FLIGHT", preflightPassed: true);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var resp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/complete-flight",
            new
            {
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                endedAt = DateTimeOffset.UtcNow,
                flightCompletedReceipt = "SD-CARD-LOT-01",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('c', 64)
            });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var missionStatus = await ScalarSqlAsync<string>("SELECT status::text FROM mission.drone_missions WHERE id = @id;", ("id", missionId));
        var attemptStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.capture_attempts WHERE id = @id;", ("id", attemptId));
        Assert.Equal("FLIGHT_COMPLETED", missionStatus);
        Assert.Equal("AWAITING_UPLOAD", attemptStatus);
    }

    [Fact(DisplayName = "TC-TR13: DroneMission InFlight -> FlightFailed moves drone to Maintenance")]
    [Trait("TestCase", "TC-TR13")]
    public async Task TcTr13DroneMissionInFlightToFlightFailed()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Capturing);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "IN_FLIGHT", missionStatus: "IN_FLIGHT", preflightPassed: true);
        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);

        using var missingReasonResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/fail-flight",
            new
            {
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                failedAt = DateTimeOffset.UtcNow,
                failureReason = "",
                failureIncidentEvidence = "ev",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('d', 64)
            });
        Assert.Equal(HttpStatusCode.BadRequest, missingReasonResp.StatusCode);

        using var validResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/fail-flight",
            new
            {
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                failedAt = DateTimeOffset.UtcNow,
                failureReason = "Strong wind gust",
                failureIncidentEvidence = "telemetry-wind-abort.log",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('e', 64)
            });
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);

        var droneStatus = await ScalarSqlAsync<string>("SELECT status::text FROM mission.drones WHERE id = @id;", ("id", graph.DroneId));
        Assert.Equal("MAINTENANCE", droneStatus);
    }

    [Fact(DisplayName = "TC-TR14: CaptureAttempt AwaitingUpload -> Uploaded when manifest frozen")]
    [Trait("TestCase", "TC-TR14")]
    public async Task TcTr14CaptureAttemptAwaitingUploadToUploaded()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingCaptureUpload);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "AWAITING_UPLOAD", missionStatus: "FLIGHT_COMPLETED", preflightPassed: true);
        _ = await SeedMissionMediaAsync(graph, missionId, "valid-raw-image-data"u8.ToArray(), uploadToFakeStorage: true);
        await SeedMissionTelemetryAsync(graph, missionId);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var resp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/input-manifest/freeze",
            new
            {
                missionId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('f', 64)
            });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var attemptStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.capture_attempts WHERE id = @id;", ("id", attemptId));
        Assert.Equal("UPLOADED", attemptStatus);
    }

    [Fact(DisplayName = "TC-TR15: CaptureAttempt Uploaded -> QualityRejected -> Single Free Re-flight")]
    [Trait("TestCase", "TC-TR15")]
    public async Task TcTr15CaptureAttemptQualityRejectedToFreeReflight()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingCaptureUpload);
        var (attemptId, _) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "UPLOADED", missionStatus: "FLIGHT_COMPLETED", preflightPassed: true);

        var initOrderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var initAttemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var rejectResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/reject-quality",
            new
            {
                expectedOrderVersion = initOrderVer,
                expectedAttemptVersion = initAttemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('1', 64),
                reason = "Severe motion blur",
                technicalQualityEvidence = "blur-metric-0.82"
            });
        Assert.Equal(HttpStatusCode.OK, rejectResp.StatusCode);

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);

        using var reflightResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/quality-reflights",
            new
            {
                droneId = graph.DroneId,
                scheduledDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2)),
                expectedOrderVersion = orderVer,
                expectedParentAttemptVersion = attemptVer,
                reason = "Free quality re-flight",
                technicalQualityEvidence = "blur-metric-0.82",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('2', 64)
            });
        Assert.Equal(HttpStatusCode.Created, reflightResp.StatusCode);

        var orderVer2 = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        using var duplicateReflightResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/quality-reflights",
            new
            {
                droneId = graph.DroneId,
                scheduledDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)),
                expectedOrderVersion = orderVer2,
                expectedParentAttemptVersion = attemptVer,
                reason = "Duplicate successor attempt",
                technicalQualityEvidence = "blur-metric-0.82",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('3', 64)
            });
        Assert.Equal(HttpStatusCode.Conflict, duplicateReflightResp.StatusCode);
    }
}
