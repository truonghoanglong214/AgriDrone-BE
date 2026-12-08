using System.Net;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// HTTP controller integration tests covering BM04 Features F-08 through F-13
/// (TC-F08-A01 through TC-F13-A02).
/// </summary>
[Collection(HttpApiTestCollection.Name)]
public sealed class V3HttpApiFeatureTestsSettlementClaimsAndPlant(AgriDroneApiWebFactory factory)
    : ApiHttpTestBase(factory)
{
    [Fact(DisplayName = "TC-F08-A01: SePay IPN rejects wrong X-Secret-Key (401) and missing amount")]
    [Trait("TestCase", "TC-F08-A01")]
    public async Task TcF08A01SepayIpnRejectsInvalidSecretAndMalformedBody()
    {
        var graph = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingDeposit,
            isSatisfiedDeposit: false);
        using var anon = CreateAnonymousClient();

        using var badSecretReq = CreateSePayIpnRequest($"AGD{graph.OrderId:N}"[..16], 100_000m, secretKey: "wrong-secret");
        using var badSecretResp = await anon.SendAsync(badSecretReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badSecretResp.StatusCode);

        using var missingAmountReq = CreateSePayIpnRequest($"AGD{graph.OrderId:N}"[..16], 100_000m, includeTransferAmount: false);
        using var missingAmountResp = await anon.SendAsync(missingAmountReq);
        Assert.True(missingAmountResp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity);

        var receiptCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.survey_funding_receipts WHERE survey_order_id = @id;",
            ("id", graph.OrderId));
        Assert.Equal(0L, receiptCount);
    }

    [Fact(DisplayName = "TC-F08-A02: Replaying valid SePay IPN is idempotent and credits deposit once")]
    [Trait("TestCase", "TC-F08-A02")]
    public async Task TcF08A02ReplayingSepayIpnCreditsDepositOnce()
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
        var evtId = $"ipn-{Guid.NewGuid():N}";
        using var req1 = CreateSePayIpnRequest(providerRef, 100_000m, eventId: evtId);
        using var resp1 = await anon.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        using var req2 = CreateSePayIpnRequest(providerRef, 100_000m, eventId: evtId);
        using var resp2 = await anon.SendAsync(req2);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);

        var receiptCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.survey_funding_receipts WHERE survey_order_id = @id;",
            ("id", graph.OrderId));
        Assert.Equal(1L, receiptCount);

        var status = await ScalarSqlAsync<string>(
            "SELECT status::text FROM survey.survey_orders WHERE id = @id;",
            ("id", graph.OrderId));
        Assert.Equal("READY_FOR_CAPTURE", status);
    }

    [Fact(DisplayName = "TC-F09-A01: Survey-result comparison rejects foreign-farm order and unsettled order")]
    [Trait("TestCase", "TC-F09-A01")]
    public async Task TcF09A01ComparisonRejectsForeignFarmAndUnsettledOrder()
    {
        var farm1 = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var art1 = await SeedOrderPipelineArtifactsAsync(farm1, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);

        var unsettled = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.AwaitingSettlement, serviceCode: "MAP", reuseAdminUserId: farm1.AdminUserId);
        _ = await SeedOrderPipelineArtifactsAsync(unsettled, targetStatus: SurveyOrderStatus.AwaitingSettlement, withReleaseProof: false);

        using var owner1 = CreateOwnerClient(farm1.OwnerUserId, farm1.TenantId, farm1.OwnerMembershipId);
        using var foreignCompare = await owner1.GetAsync(
            $"/api/v3/tenant-owner/farms/{farm1.FarmId}/survey-results/compare?fromOrderId={unsettled.OrderId}&toOrderId={farm1.OrderId}");
        Assert.True(foreignCompare.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);

        using var ownerUnsettled = CreateOwnerClient(unsettled.OwnerUserId, unsettled.TenantId, unsettled.OwnerMembershipId);
        using var unsettledCompare = await ownerUnsettled.GetAsync(
            $"/api/v3/tenant-owner/farms/{unsettled.FarmId}/survey-results/compare?fromOrderId={unsettled.OrderId}&toOrderId={art1.MapId}");
        Assert.True(unsettledCompare.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
    }

    [Fact(DisplayName = "TC-F09-A02: Tenant B owner receives 404 reading Tenant A published result")]
    [Trait("TestCase", "TC-F09-A02")]
    public async Task TcF09A02ForeignTenantOwnerReceives404ReadingPublishedResult()
    {
        var tenantA = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        _ = await SeedOrderPipelineArtifactsAsync(tenantA, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);
        var tenantB = await SeedOrderGraphAsync(reuseAdminUserId: tenantA.AdminUserId);

        using var ownerB = CreateOwnerClient(tenantB.OwnerUserId, tenantB.TenantId, tenantB.OwnerMembershipId);
        using var resultResp = await ownerB.GetAsync(
            $"/api/v3/tenant-owner/survey-orders/{tenantA.OrderId}/published-result");
        using var imageResp = await ownerB.GetAsync(
            $"/api/v3/tenant-owner/survey-orders/{tenantA.OrderId}/published-result/images/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, resultResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, imageResp.StatusCode);
    }

    [Fact(DisplayName = "TC-F10-A01: Quality claim submitted after stored deadline is rejected")]
    [Trait("TestCase", "TC-F10-A01")]
    public async Task TcF10A01QualityClaimAfterDeadlineRejected()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var artifacts = await SeedOrderPipelineArtifactsAsync(
            graph,
            targetStatus: SurveyOrderStatus.Completed,
            withReleaseProof: true,
            claimDeadlineOverrideUtc: DateTimeOffset.UtcNow.AddMinutes(-5));

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var windowResp = await owner.GetAsync($"/api/tenant-owner/survey-orders/{graph.OrderId}/quality-refunds/claim-window");
        Assert.Equal(HttpStatusCode.OK, windowResp.StatusCode);
        using var windowJson = await ReadJsonAsync(windowResp);
        Assert.False(windowJson.RootElement.GetProperty("canReport").GetBoolean());

        using var claimResp = await PostJsonAsync(
            owner,
            $"/api/tenant-owner/survey-orders/{graph.OrderId}/quality-refunds",
            new
            {
                issues = new[] { new { poleCode = "POLE-A01", issueType = "WRONG_POLE", details = "Late claim" } },
                description = "Submitted after expiry",
                evidenceReference = "ev-late-01",
                recipientBankName = "Vietcombank",
                recipientAccountNumber = "0123456789",
                recipientAccountName = "OWNER",
                publicationId = artifacts.PublicationId
            });

        Assert.True(claimResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
        var caseCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.quality_refund_cases WHERE survey_order_id = @id;",
            ("id", graph.OrderId));
        Assert.Equal(0L, caseCount);
    }

    [Fact(DisplayName = "TC-F10-A02: Only SystemAdmin can decide a quality refund case")]
    [Trait("TestCase", "TC-F10-A02")]
    public async Task TcF10A02OnlySystemAdminCanDecideQualityRefund()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var caseId = Guid.NewGuid();
        var body = new { approve = true, reason = "Unauthorized attempt", expectedVersion = 1u };

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var ownerResp = await PostJsonAsync(
            owner, $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/decision", body);
        Assert.Equal(HttpStatusCode.Forbidden, ownerResp.StatusCode);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var mgrResp = await PostJsonAsync(
            manager, $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/decision", body);
        Assert.Equal(HttpStatusCode.Forbidden, mgrResp.StatusCode);
    }

    [Fact(DisplayName = "TC-F11-A01: Revenue dashboard rejects invalid month (0 and 13)")]
    [Trait("TestCase", "TC-F11-A01")]
    public async Task TcF11A01RevenueDashboardRejectsInvalidMonth()
    {
        var graph = await SeedOrderGraphAsync();
        using var admin = CreateAdminClient(graph.AdminUserId);

        using var m13 = await admin.GetAsync("/api/v3/system-admin/reports/revenue?year=2026&month=13");
        using var m0 = await admin.GetAsync("/api/v3/system-admin/reports/revenue?year=2026&month=0");

        Assert.True(m13.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);
        Assert.True(m0.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);
    }

    [Fact(DisplayName = "TC-F11-A02: Revenue Excel export returns 403 for TenantOwner and SystemManager")]
    [Trait("TestCase", "TC-F11-A02")]
    public async Task TcF11A02RevenueExcelExportClosedToNonAdmins()
    {
        var graph = await SeedOrderGraphAsync();

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var ownerResp = await owner.GetAsync("/api/v3/system-admin/reports/revenue/export?year=2026&month=11");
        Assert.Equal(HttpStatusCode.Forbidden, ownerResp.StatusCode);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var mgrResp = await manager.GetAsync("/api/v3/system-admin/reports/revenue/export?year=2026&month=11");
        Assert.Equal(HttpStatusCode.Forbidden, mgrResp.StatusCode);
    }

    [Fact(DisplayName = "TC-F12-A01: Follow-up booking on farm without published baseline returns 409")]
    [Trait("TestCase", "TC-F12-A01")]
    public async Task TcF12A01FollowUpWithoutPublishedBaselineReturns409()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.ReadyForCapture, isFollowUp: false);
        await EnsureFullActivationBundleAsync(graph.AdminUserId);

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        var idemKey = $"f12-a01-{Guid.NewGuid():N}";
        using var resp = await PostJsonAsync(
            owner,
            "/api/v3/tenant-owner/survey-requests",
            new
            {
                surveyServiceId = graph.ServiceId,
                farmId = graph.FarmId,
                estimatedPoleCount = 100
            },
            new Dictionary<string, string> { ["Idempotency-Key"] = idemKey });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var count = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM survey.survey_requests WHERE idempotency_key = @k;",
            ("k", idemKey));
        Assert.Equal(0L, count);
    }

    [Fact(DisplayName = "TC-F12-A02: Owner cannot book follow-up for a farm of another tenant")]
    [Trait("TestCase", "TC-F12-A02")]
    public async Task TcF12A02OwnerCannotBookFollowUpForForeignTenantFarm()
    {
        var tenantA = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, isFollowUp: true);
        var tenantB = await SeedOrderGraphAsync(reuseAdminUserId: tenantA.AdminUserId);
        await EnsureFullActivationBundleAsync(tenantA.AdminUserId);

        using var ownerB = CreateOwnerClient(tenantB.OwnerUserId, tenantB.TenantId, tenantB.OwnerMembershipId);
        var idemKey = $"f12-a02-{Guid.NewGuid():N}";
        using var resp = await PostJsonAsync(
            ownerB,
            "/api/v3/tenant-owner/survey-requests",
            new
            {
                surveyServiceId = tenantA.ServiceId,
                farmId = tenantA.FarmId,
                estimatedPoleCount = 80
            },
            new Dictionary<string, string> { ["Idempotency-Key"] = idemKey });

        Assert.True(resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);
    }

    [Fact(DisplayName = "TC-F13-A01: Plant retire/replace without valid evidence does not retire Active plant")]
    [Trait("TestCase", "TC-F13-A01")]
    public async Task TcF13A01ReplaceWithoutEvidenceDoesNotRetirePlant()
    {
        var baseGraph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var baseArtifacts = await SeedOrderPipelineArtifactsAsync(
            baseGraph, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);

        var followGraph = await SeedFollowUpOrderAsync(baseGraph, baseArtifacts.MapId);
        var followDraft = await SeedOrderPipelineArtifactsAsync(
            followGraph,
            asDraftOnly: true,
            isFollowUpDraft: true,
            existingBaselineMapId: baseArtifacts.MapId,
            existingPlantProfileId: baseArtifacts.PlantProfileId,
            existingPlantId: null);

        using var manager = CreateManagerClient(baseGraph.ManagerUserId);
        using var reviewResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{followDraft.MapId}/candidates/{followDraft.CandidateId}/review",
            new
            {
                decision = "Replace",
                correctedLongitude = (double?)null,
                correctedLatitude = (double?)null,
                correctedRowIndex = (int?)null,
                correctedColumnIndex = (int?)null,
                correctedMatchedPlantId = (Guid?)null,
                reason = (string?)null
            });
        Assert.True(reviewResp.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest);

        using var lifecycleResp = await manager.GetAsync($"/api/farms/{baseGraph.FarmId}/plants/{baseArtifacts.PlantId}/lifecycle");
        Assert.Equal(HttpStatusCode.OK, lifecycleResp.StatusCode);
        using var json = await ReadJsonAsync(lifecycleResp);
        var lifecycleStatus = json.RootElement.GetProperty("lifecycleStatus").GetString();
        Assert.Equal("ACTIVE", lifecycleStatus, ignoreCase: true);
    }

    [Fact(DisplayName = "TC-F13-A02: Foreign tenant owner receives 404/403 reading plant lifecycle history")]
    [Trait("TestCase", "TC-F13-A02")]
    public async Task TcF13A02ForeignOwnerCannotReadPlantLifecycleHistory()
    {
        var tenantA = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var artifacts = await SeedOrderPipelineArtifactsAsync(
            tenantA, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);
        var tenantB = await SeedOrderGraphAsync(reuseAdminUserId: tenantA.AdminUserId);

        using var ownerB = CreateOwnerClient(tenantB.OwnerUserId, tenantB.TenantId, tenantB.OwnerMembershipId);
        using var resp = await ownerB.GetAsync(
            $"/api/farms/{tenantA.FarmId}/plants/{artifacts.PlantId}/lifecycle");

        Assert.True(resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);
    }
}
