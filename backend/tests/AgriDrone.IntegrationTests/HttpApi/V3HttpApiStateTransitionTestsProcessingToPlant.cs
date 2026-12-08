using System.Net;
using System.Net.Http.Headers;
using AgriDrone.Modules.Surveys.Domain;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// HTTP controller state transition tests covering TR-16 through TR-29
/// (TC-TR16 through TC-TR29, including forbidden transitions TR-19, TR-23, TR-26).
/// </summary>
[Collection(HttpApiTestCollection.Name)]
public sealed class V3HttpApiStateTransitionTestsProcessingToPlant(AgriDroneApiWebFactory factory)
    : ApiHttpTestBase(factory)
{
    [Fact(DisplayName = "TC-TR16: SurveyOrder AwaitingInputReview -> AwaitingProcessing via input-approval")]
    [Trait("TestCase", "TC-TR16")]
    public async Task TcTr16InputApprovalAdvancesOrderToProcessing()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingCaptureUpload);
        var (attemptId, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "AWAITING_UPLOAD", missionStatus: "READY_FOR_PROCESSING", preflightPassed: true);
        _ = await SeedMissionMediaAsync(graph, missionId, "valid-image-bytes"u8.ToArray(), uploadToFakeStorage: true);
        await SeedMissionTelemetryAsync(graph, missionId);

        var initOrderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var initAttemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var freezeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/input-manifest/freeze",
            new
            {
                missionId,
                expectedOrderVersion = initOrderVer,
                expectedAttemptVersion = initAttemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('a', 64)
            });
        Assert.Equal(HttpStatusCode.Created, freezeResp.StatusCode);
        using var freezeJson = await ReadJsonAsync(freezeResp);
        var manifestId = freezeJson.RootElement.GetProperty("manifestId").GetGuid();
        var manifestFp = freezeJson.RootElement.GetProperty("manifestFingerprint").GetString()!;
        var processingJobId = freezeJson.RootElement.GetProperty("processingJobId").GetGuid();

        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var attemptVer = await GetVersionAsync("survey.capture_attempts", attemptId);

        using var approveResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts/{attemptId}/input-approval",
            new
            {
                manifestId,
                manifestFingerprint = manifestFp,
                processingJobId,
                expectedOrderVersion = orderVer,
                expectedAttemptVersion = attemptVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('b', 64),
                notes = "All images verified"
            });

        Assert.Equal(HttpStatusCode.Created, approveResp.StatusCode);
        var attemptStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.capture_attempts WHERE id = @id;", ("id", attemptId));
        var orderStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        Assert.Equal("PROCESSING", attemptStatus);
        Assert.Equal("PROCESSING", orderStatus);
    }

    [Fact(DisplayName = "TC-TR17: MappingJob Metashape failure falls back cleanly to NodeODM -> Completed")]
    [Trait("TestCase", "TC-TR17")]
    public async Task TcTr17MappingJobMetashapeFailureFallsBackToOdmCompleted()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing);
        var (_, missionId) = await SeedPreparedAttemptAsync(
            graph, attemptStatus: "PROCESSING", missionStatus: "AWAITING_REVIEW", preflightPassed: true);
        _ = await SeedMissionMediaAsync(graph, missionId, "ortho-photo-bytes"u8.ToArray(), uploadToFakeStorage: true);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        Factory.MetashapeService.FailMetashapeEngine = true;
        try
        {
            using var metashapeFailResp = await PostJsonAsync(
                manager,
                $"/api/missions/{missionId}/farms/{graph.FarmId}/process-metashape",
                new { });
            Assert.False(metashapeFailResp.IsSuccessStatusCode);

            using var odmResp = await PostJsonAsync(
                manager,
                $"/api/missions/{missionId}/farms/{graph.FarmId}/process-odm",
                new { });
            Assert.Equal(HttpStatusCode.OK, odmResp.StatusCode);

            using var statusResp = await manager.GetAsync(
                $"/api/missions/{missionId}/farms/{graph.FarmId}/orthophoto-status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            using var statusJson = await ReadJsonAsync(statusResp);
            Assert.Equal("COMPLETED", statusJson.RootElement.GetProperty("status").GetString(), ignoreCase: true);
        }
        finally
        {
            Factory.MetashapeService.FailMetashapeEngine = false;
        }
    }

    [Fact(DisplayName = "TC-TR18: FarmBaseMapVersion Draft -> InternalApproved")]
    [Trait("TestCase", "TC-TR18")]
    public async Task TcTr18BaseMapDraftToInternalApproved()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing, serviceCode: "MAP");
        var draft = await SeedOrderPipelineArtifactsAsync(graph, asDraftOnly: true);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var reviewBatchResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/candidates/review-batch",
            new
            {
                reviews = new[]
                {
                    new
                    {
                        candidateId = draft.CandidateId,
                        decision = "CreateNew",
                        correctedLongitude = (double?)null,
                        correctedLatitude = (double?)null,
                        correctedRowIndex = (int?)1,
                        correctedColumnIndex = (int?)1,
                        correctedMatchedPlantId = (Guid?)null,
                        reason = "Verified baseline pole"
                    }
                },
                batchReason = "Reviewed baseline candidates"
            });
        Assert.Equal(HttpStatusCode.OK, reviewBatchResp.StatusCode);

        using var valResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/validate");
        Assert.Equal(HttpStatusCode.OK, valResp.StatusCode);
        using var valJson = await ReadJsonAsync(valResp);
        Assert.True(valJson.RootElement.GetProperty("isValid").GetBoolean());

        using var appResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/approve-internal");
        Assert.Equal(HttpStatusCode.OK, appResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM farm.farm_base_map_versions WHERE id = @id;", ("id", draft.MapId));
        Assert.Equal("INTERNAL_APPROVED", status);
    }

    [Fact(DisplayName = "TC-TR19: FarmBaseMapVersion InternalApproved -> Draft [FORBIDDEN - HTTP 409]")]
    [Trait("TestCase", "TC-TR19")]
    public async Task TcTr19InternalApprovedBaseMapCannotBeReReviewed()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingSettlement, serviceCode: "MAP");
        var artifacts = await SeedOrderPipelineArtifactsAsync(
            graph, targetStatus: SurveyOrderStatus.AwaitingSettlement, withReleaseProof: false);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var resp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{artifacts.MapId}/candidates/{artifacts.CandidateId}/review",
            new
            {
                decision = "Reject",
                correctedLongitude = (double?)null,
                correctedLatitude = (double?)null,
                correctedRowIndex = (int?)null,
                correctedColumnIndex = (int?)null,
                correctedMatchedPlantId = (Guid?)null,
                reason = "Attempted mutation after internal approval"
            });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var status = await ScalarSqlAsync<string>("SELECT status::text FROM farm.farm_base_map_versions WHERE id = @id;", ("id", artifacts.MapId));
        Assert.Equal("INTERNAL_APPROVED", status);
    }

    [Fact(DisplayName = "TC-TR20: SurveyOrder Processing -> AwaitingSettlement via result freeze & invoice finalize")]
    [Trait("TestCase", "TC-TR20")]
    public async Task TcTr20OrderProcessingToAwaitingSettlementOnInvoiceFinalize()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Processing, serviceCode: "MAP");
        var draft = await SeedOrderPipelineArtifactsAsync(graph, asDraftOnly: true);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var reviewBatchResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/candidates/review-batch",
            new
            {
                reviews = new[]
                {
                    new
                    {
                        candidateId = draft.CandidateId,
                        decision = "CreateNew",
                        correctedLongitude = (double?)null,
                        correctedLatitude = (double?)null,
                        correctedRowIndex = (int?)1,
                        correctedColumnIndex = (int?)1,
                        correctedMatchedPlantId = (Guid?)null,
                        reason = "Confirmed pole"
                    }
                },
                batchReason = "Review baseline"
            });
        Assert.Equal(HttpStatusCode.OK, reviewBatchResp.StatusCode);

        using var approveMapResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{graph.FarmId}/base-map-drafts/{draft.MapId}/approve-internal");
        Assert.Equal(HttpStatusCode.OK, approveMapResp.StatusCode);

        using var reviewReadResp = await manager.GetAsync($"/api/v3/system-manager/survey-orders/{graph.OrderId}/result-review");
        Assert.Equal(HttpStatusCode.OK, reviewReadResp.StatusCode);
        using var reviewJson = await ReadJsonAsync(reviewReadResp);
        var orderVer = reviewJson.RootElement.GetProperty("orderVersion").GetUInt32();
        var attemptId = reviewJson.RootElement.GetProperty("captureAttemptId").GetGuid();
        var countId = reviewJson.RootElement.GetProperty("verifiedPoleCountSnapshotId").GetGuid();
        var countFp = reviewJson.RootElement.GetProperty("countSnapshotFingerprint").GetString()!;

        using var freezeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/result-review/freeze",
            new
            {
                operationId = Guid.NewGuid(),
                expectedOrderVersion = orderVer,
                expectedAttemptId = attemptId,
                expectedCountSnapshotId = countId,
                expectedCountFingerprint = countFp,
                reviewDecision = "APPROVED",
                freezeReason = "Internal result approved"
            });
        Assert.Equal(HttpStatusCode.Created, freezeResp.StatusCode);
        using var freezeJson = await ReadJsonAsync(freezeResp);
        var orderVer2 = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        var appRevId = freezeJson.RootElement.GetProperty("approvedResultRevisionId").GetGuid();
        var appFp = freezeJson.RootElement.GetProperty("approvedResultFingerprint").GetString()!;

        using var staleFinalize = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/invoice/finalize",
            new
            {
                operationId = Guid.NewGuid(),
                expectedOrderVersion = orderVer,
                expectedApprovedResultRevisionId = appRevId,
                expectedApprovedResultFingerprint = appFp,
                expectedCountSnapshotId = countId,
                expectedCountFingerprint = countFp,
                finalizationReason = "Stale version test"
            });
        Assert.Equal(HttpStatusCode.Conflict, staleFinalize.StatusCode);

        using var finalizeResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/invoice/finalize",
            new
            {
                operationId = Guid.NewGuid(),
                expectedOrderVersion = orderVer2,
                expectedApprovedResultRevisionId = appRevId,
                expectedApprovedResultFingerprint = appFp,
                expectedCountSnapshotId = countId,
                expectedCountFingerprint = countFp,
                finalizationReason = "Finalize invoice"
            });
        Assert.Equal(HttpStatusCode.Created, finalizeResp.StatusCode);

        var orderStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        Assert.Equal("AWAITING_SETTLEMENT", orderStatus);
    }

    [Fact(DisplayName = "TC-TR21: SurveyInvoiceRevision Draft -> Issued -> Superseded on pre-release correction")]
    [Trait("TestCase", "TC-TR21")]
    public async Task TcTr21InvoiceRevisionIssuedToSupersededOnCorrection()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingSettlement, serviceCode: "MAP", pricePerPole: 100_000);
        var artifacts = await SeedOrderPipelineArtifactsAsync(
            graph, targetStatus: SurveyOrderStatus.AwaitingSettlement, withReleaseProof: false);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);

        using var correctResp = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/invoice/corrections",
            new
            {
                operationId = Guid.NewGuid(),
                expectedOrderVersion = orderVer,
                expectedCurrentApprovedResultRevisionId = artifacts.ApprovalId,
                expectedCurrentApprovedResultFingerprint = artifacts.ApprovalFingerprint,
                expectedCurrentInvoiceRevisionId = artifacts.InvoiceId,
                expectedCurrentInvoiceFingerprint = artifacts.InvoiceFingerprint,
                expectedCurrentCountSnapshotId = artifacts.CountSnapshotId,
                expectedCurrentCountFingerprint = artifacts.CountFingerprint,
                reviewDecision = "APPROVED",
                correctionReason = "Confirm boundary pole exclusion",
                itemCorrections = new[]
                {
                    new
                    {
                        mappingCandidateId = artifacts.CandidateId,
                        isAccepted = false,
                        exclusionReason = "Outside revised row alignment",
                        expectedPlantProfileId = (Guid?)artifacts.PlantProfileId
                    }
                },
                zeroPoleReasonCode = "ZERO_VALID_POLES",
                zeroPoleEvidenceReference = "ortho-review-proof-01"
            });

        Assert.Equal(HttpStatusCode.Created, correctResp.StatusCode);
        var oldStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_invoice_revisions WHERE id = @id;", ("id", artifacts.InvoiceId));
        var activeCount = await ScalarSqlAsync<long>("SELECT COUNT(*) FROM survey.survey_invoice_revisions WHERE survey_order_id = @id AND status = 'CURRENT';", ("id", graph.OrderId));
        Assert.Equal("SUPERSEDED", oldStatus);
        Assert.Equal(1L, activeCount);
    }

    [Fact(DisplayName = "TC-TR22: SurveyOrder AwaitingSettlement -> Completed on balance settlement & dual unlock")]
    [Trait("TestCase", "TC-TR22")]
    public async Task TcTr22BalanceSettlementCompletesOrderAndUnlocksResult()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.AwaitingSettlement, serviceCode: "MAP", pricePerPole: 150_000);
        await EnsureFullActivationBundleAsync(graph.AdminUserId);
        _ = await SeedOrderPipelineArtifactsAsync(graph, targetStatus: SurveyOrderStatus.AwaitingSettlement, withReleaseProof: false);

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var invResp = await owner.GetAsync($"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/invoice");
        Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
        using var invJson = await ReadJsonAsync(invResp);
        var checkoutToken = invJson.RootElement.GetProperty("checkoutToken").GetString()!;
        var dueAmount = invJson.RootElement.GetProperty("dueAmount").GetDecimal();
        Assert.True(dueAmount > 0m);

        using var checkoutResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/balance-checkouts",
            new { checkoutToken, idempotencyKey = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Created, checkoutResp.StatusCode);
        using var chkJson = await ReadJsonAsync(checkoutResp);
        var providerRef = chkJson.RootElement.GetProperty("providerReference").GetString()!;

        using var anon = CreateAnonymousClient();
        var eid = $"bal-ipn-{Guid.NewGuid():N}";
        using var ipn1 = CreateSePayIpnRequest(providerRef, dueAmount, eventId: eid);
        using var resp1 = await anon.SendAsync(ipn1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        using var ipn2 = CreateSePayIpnRequest(providerRef, dueAmount, eventId: eid);
        using var resp2 = await anon.SendAsync(ipn2);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);

        await DispatchLatestOutboxReleaseEvaluationAsync(graph.OrderId);

        var status = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", graph.OrderId));
        var releaseCount = await ScalarSqlAsync<long>("SELECT COUNT(*) FROM survey.v3_survey_releases WHERE survey_order_id = @id;", ("id", graph.OrderId));
        Assert.Equal("COMPLETED", status);
        Assert.Equal(1L, releaseCount);
    }

    [Fact(DisplayName = "TC-TR23: SurveyOrder Completed -> ReadyForCapture [FORBIDDEN - HTTP 409]; Follow-up books new order")]
    [Trait("TestCase", "TC-TR23")]
    public async Task TcTr23CompletedOrderRejectsNewCaptureAndFollowUpBooksNewOrder()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        await EnsureFullActivationBundleAsync(graph.AdminUserId);
        _ = await SeedOrderPipelineArtifactsAsync(graph, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);

        using var manager = CreateManagerClient(graph.ManagerUserId);
        var orderVer = await GetVersionAsync("survey.survey_orders", graph.OrderId);
        using var startNewAttempt = await PostJsonAsync(
            manager,
            $"/api/v3/system-manager/survey-orders/{graph.OrderId}/capture-attempts",
            new
            {
                droneId = graph.DroneId,
                expectedOrderVersion = orderVer,
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('7', 64),
                reason = "Try capture on completed order"
            });
        Assert.Equal(HttpStatusCode.Conflict, startNewAttempt.StatusCode);

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var followUpResp = await PostJsonAsync(
            owner,
            "/api/v3/tenant-owner/survey-requests",
            new { surveyServiceId = graph.ServiceId, farmId = graph.FarmId, estimatedPoleCount = 120 },
            new Dictionary<string, string> { ["Idempotency-Key"] = $"tr23-fu-{Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, followUpResp.StatusCode);
    }

    [Fact(DisplayName = "TC-TR24: SurveyOrder Pre-Completion -> Cancelled retains deposit in CancellationRetention")]
    [Trait("TestCase", "TC-TR24")]
    public async Task TcTr24PreCompletionCancellationRetainsDepositAndCompletedRejectsCancel()
    {
        var preCap = await SeedOrderGraphAsync(
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            isSatisfiedDeposit: true,
            ownerCancellationCutoffHours: 0,
            proposedCaptureStartAt: DateTimeOffset.UtcNow.AddDays(5));

        var preVer = await GetVersionAsync("survey.survey_orders", preCap.OrderId);
        using var owner = CreateOwnerClient(preCap.OwnerUserId, preCap.TenantId, preCap.OwnerMembershipId);
        using var cancelResp = await PostJsonAsync(
            owner,
            $"/api/v3/tenant-owner/survey-orders/{preCap.OrderId}/cancellation",
            new
            {
                expectedOrderVersion = preVer,
                reasonCode = "OWNER_REQUESTED_CANCELLATION",
                reasonDescription = "Owner cancels before capture",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('8', 64)
            });
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        var preStatus = await ScalarSqlAsync<string>("SELECT status::text FROM survey.survey_orders WHERE id = @id;", ("id", preCap.OrderId));
        var refundObligations = await ScalarSqlAsync<long>("SELECT COUNT(*) FROM survey.survey_refund_obligations WHERE survey_order_id = @id;", ("id", preCap.OrderId));
        Assert.Equal("CANCELLED", preStatus);
        Assert.Equal(0L, refundObligations);

        var completed = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, reuseAdminUserId: preCap.AdminUserId);
        var compVer = await GetVersionAsync("survey.survey_orders", completed.OrderId);
        using var ownerDone = CreateOwnerClient(completed.OwnerUserId, completed.TenantId, completed.OwnerMembershipId);
        using var cancelDoneResp = await PostJsonAsync(
            ownerDone,
            $"/api/v3/tenant-owner/survey-orders/{completed.OrderId}/cancellation",
            new
            {
                expectedOrderVersion = compVer,
                reasonCode = "OWNER_REQUESTED_CANCELLATION",
                reasonDescription = "Cannot cancel completed",
                operationId = Guid.NewGuid(),
                payloadFingerprint = new string('9', 64)
            });
        Assert.Equal(HttpStatusCode.Conflict, cancelDoneResp.StatusCode);
    }

    [Fact(DisplayName = "TC-TR25: QualityRefundCase Submitted -> Approved after Manager verification")]
    [Trait("TestCase", "TC-TR25")]
    public async Task TcTr25QualityRefundSubmittedToApprovedWithManagerVerification()
    {
        var (graph, artifacts, caseId) = await SeedSubmittedQualityRefundCaseAsync();

        var caseVer1 = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var verifyResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/verify",
            new
            {
                findings = new[] { new { poleCode = "POLE-A01", confirmedError = true, reason = "Confirmed mislocated pole" } },
                reason = "Verified against imagery",
                expectedVersion = caseVer1
            });
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

        var ver = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        using var decideResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/decision",
            new { approve = true, reason = "Approve within refund cap", expectedVersion = ver });

        Assert.Equal(HttpStatusCode.OK, decideResp.StatusCode);
        var caseStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.quality_refund_cases WHERE id = @id;", ("id", caseId));
        Assert.Equal("Approved", caseStatus);
        _ = artifacts;
    }

    [Fact(DisplayName = "TC-TR26: QualityRefundCase Submitted -> Approved without Manager verification [FORBIDDEN - HTTP 409]")]
    [Trait("TestCase", "TC-TR26")]
    public async Task TcTr26QualityRefundCannotBeApprovedWithoutManagerVerification()
    {
        var (graph, _, caseId) = await SeedSubmittedQualityRefundCaseAsync();

        var caseVer = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        using var resp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/decision",
            new { approve = true, reason = "Skipping verification", expectedVersion = caseVer });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var caseStatus = await ScalarSqlAsync<string>("SELECT status FROM survey.quality_refund_cases WHERE id = @id;", ("id", caseId));
        Assert.Equal("Submitted", caseStatus);
    }

    [Fact(DisplayName = "TC-TR27: QualityRefundCase Approved -> Refunded revokes owner access and rejects duplicate")]
    [Trait("TestCase", "TC-TR27")]
    public async Task TcTr27QualityRefundApprovedToRefundedRevokesAccess()
    {
        var (graph, _, caseId) = await SeedSubmittedQualityRefundCaseAsync();

        var caseVer1 = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var manager = CreateManagerClient(graph.ManagerUserId);
        using var verifyResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/verify",
            new
            {
                findings = new[] { new { poleCode = "POLE-A01", confirmedError = true, reason = "Confirmed error" } },
                reason = "Verified",
                expectedVersion = caseVer1
            });
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);

        var ver2 = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var admin = CreateAdminClient(graph.AdminUserId);
        using var decideResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/decision",
            new { approve = true, reason = "Approved refund", expectedVersion = ver2 });
        Assert.Equal(HttpStatusCode.OK, decideResp.StatusCode);

        byte[] pngBytes = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13];
        using var multipart = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(pngBytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
        multipart.Add(fileContent, "file", "receipt.png");

        using var uploadResp = await admin.PostAsync(
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/transfer-evidence", multipart);
        Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
        using var uploadJson = await ReadJsonAsync(uploadResp);
        var evidenceRef = uploadJson.RootElement.GetProperty("transferEvidenceReference").GetString()!;

        var ver3 = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var transferResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/record-transfer",
            new { bankTransferReference = "TX-BANK-001", expectedVersion = ver3, transferEvidenceReference = evidenceRef });
        Assert.Equal(HttpStatusCode.OK, transferResp.StatusCode);

        var ver4 = await GetVersionAsync("survey.quality_refund_cases", caseId);
        using var duplicateTransferResp = await PostJsonAsync(
            admin,
            $"/api/system-admin/survey-orders/{graph.OrderId}/quality-refunds/{caseId}/record-transfer",
            new { bankTransferReference = "TX-BANK-002", expectedVersion = ver4, transferEvidenceReference = evidenceRef });
        Assert.Equal(HttpStatusCode.Conflict, duplicateTransferResp.StatusCode);

        var status = await ScalarSqlAsync<string>("SELECT status FROM survey.quality_refund_cases WHERE id = @id;", ("id", caseId));
        Assert.Equal("Refunded", status);

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var publishedRead = await owner.GetAsync($"/api/v3/tenant-owner/survey-orders/{graph.OrderId}/published-result");
        Assert.Equal(HttpStatusCode.NotFound, publishedRead.StatusCode);
    }

    [Fact(DisplayName = "TC-TR28: PlantProfile Active -> Retired/Replaced preserves lifecycle history")]
    [Trait("TestCase", "TC-TR28")]
    public async Task TcTr28PlantProfileRetiredOrReplacedPreservesHistory()
    {
        var baseGraph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var baseArt = await SeedOrderPipelineArtifactsAsync(baseGraph, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);
        var fuGraph = await SeedFollowUpOrderAsync(baseGraph, baseArt.MapId);

        var fuDraft = await SeedOrderPipelineArtifactsAsync(
            fuGraph,
            asDraftOnly: true,
            isFollowUpDraft: true,
            existingBaselineMapId: baseArt.MapId,
            existingPlantProfileId: baseArt.PlantProfileId,
            existingPlantId: baseArt.PlantId,
            candidateTreeId: "POLE-A01-R2");

        using var manager = CreateManagerClient(baseGraph.ManagerUserId);
        using var replaceResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{fuDraft.MapId}/candidates/{fuDraft.CandidateId}/review",
            new
            {
                decision = "Replace",
                correctedLongitude = 106.500002,
                correctedLatitude = 10.500002,
                correctedRowIndex = 1,
                correctedColumnIndex = 1,
                correctedMatchedPlantId = baseArt.PlantId,
                reason = "Dead dragon fruit pole replaced per field verification photo"
            });
        Assert.Equal(HttpStatusCode.OK, replaceResp.StatusCode);

        using var approveResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{fuDraft.MapId}/approve-internal");
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        var oldPlantStatus = await ScalarSqlAsync<string>("SELECT lifecycle_status::text FROM plant.plants WHERE id = @id;", ("id", baseArt.PlantId));
        Assert.NotEqual("Active", oldPlantStatus);

        using var historyResp = await manager.GetAsync($"/api/farms/{baseGraph.FarmId}/plants/{baseArt.PlantId}/lifecycle");
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
    }

    [Fact(DisplayName = "TC-TR29: PlantProfileObservation Candidate -> Approved Observation blocks unresolved")]
    [Trait("TestCase", "TC-TR29")]
    public async Task TcTr29CandidateToApprovedObservationBlocksUnresolved()
    {
        var baseGraph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP");
        var baseArt = await SeedOrderPipelineArtifactsAsync(baseGraph, targetStatus: SurveyOrderStatus.Completed, withReleaseProof: true);
        var fuGraph = await SeedFollowUpOrderAsync(baseGraph, baseArt.MapId);

        var fuDraft = await SeedOrderPipelineArtifactsAsync(
            fuGraph,
            asDraftOnly: true,
            isFollowUpDraft: true,
            existingBaselineMapId: baseArt.MapId,
            existingPlantProfileId: baseArt.PlantProfileId,
            existingPlantId: baseArt.PlantId,
            candidateNeedsReview: true);

        using var manager = CreateManagerClient(baseGraph.ManagerUserId);
        using var blockedApprove = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{fuDraft.MapId}/approve-internal");
        Assert.True(blockedApprove.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);

        using var reviewBatchResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{fuDraft.MapId}/candidates/review-batch",
            new
            {
                reviews = new[]
                {
                    new
                    {
                        candidateId = fuDraft.CandidateId,
                        decision = "MatchExisting",
                        correctedLongitude = (double?)null,
                        correctedLatitude = (double?)null,
                        correctedRowIndex = (int?)1,
                        correctedColumnIndex = (int?)1,
                        correctedMatchedPlantId = (Guid?)baseArt.PlantId,
                        reason = "Matched baseline POLE-A01"
                    }
                },
                batchReason = "Batch resolved"
            });
        Assert.Equal(HttpStatusCode.OK, reviewBatchResp.StatusCode);

        using var approvedResp = await PostJsonAsync(
            manager,
            $"/api/system-manager/farms/{baseGraph.FarmId}/base-map-drafts/{fuDraft.MapId}/approve-internal");
        Assert.Equal(HttpStatusCode.OK, approvedResp.StatusCode);

        var obsCount = await ScalarSqlAsync<long>(
            "SELECT COUNT(*) FROM plant.plant_profile_observations WHERE plant_profile_id = @id;",
            ("id", baseArt.PlantProfileId));
        Assert.True(obsCount >= 1L);
    }

    private async Task<(ApiGraph Graph, ReleasedArtifacts Artifacts, Guid CaseId)> SeedSubmittedQualityRefundCaseAsync()
    {
        var graph = await SeedOrderGraphAsync(initialStatus: SurveyOrderStatus.Completed, serviceCode: "MAP", pricePerPole: 100_000);
        var artifacts = await SeedOrderPipelineArtifactsAsync(
            graph,
            targetStatus: SurveyOrderStatus.Completed,
            withReleaseProof: true,
            claimDeadlineOverrideUtc: DateTimeOffset.UtcNow.AddDays(7));

        using var owner = CreateOwnerClient(graph.OwnerUserId, graph.TenantId, graph.OwnerMembershipId);
        using var claimResp = await PostJsonAsync(
            owner,
            $"/api/tenant-owner/survey-orders/{graph.OrderId}/quality-refunds",
            new
            {
                issues = new[] { new { poleCode = "POLE-A01", issueType = "WRONG_POLE", details = "Mismatched pole coordinate" } },
                description = "Pole position inaccurate",
                evidenceReference = "ev-field-photo-01",
                recipientBankName = "Vietcombank",
                recipientAccountNumber = "0123456789",
                recipientAccountName = "OWNER TEST",
                publicationId = artifacts.PublicationId
            });
        Assert.Equal(HttpStatusCode.Created, claimResp.StatusCode);
        using var claimJson = await ReadJsonAsync(claimResp);
        var caseId = claimJson.RootElement.GetProperty("id").GetGuid();
        return (graph, artifacts, caseId);
    }
}
