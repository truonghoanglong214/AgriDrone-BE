using System.Text.Json;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Domain.Drones;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V303H2CancellationAcceptanceTests : V303H2IntegrationTestBase
{
    public V303H2CancellationAcceptanceTests() : base("v303h2_cancel")
    {
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public async Task OwnerCancellationUsesPinnedDeadlineAndAllowsReplayAfterIt(
        int secondsFromDeadline, bool allowed)
    {
        const int cutoffHours = 24;
        var captureStart = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddDays(3);
        var deadline = captureStart.AddHours(-cutoffHours);
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName, ownerCancellationCutoffHours: cutoffHours,
            proposedCaptureStartAt: captureStart, hasRecordedConfirmedCaptureStart: true);
        await using var context = CreateContext(DatabaseName);
        var clock = new TestClock(deadline.AddSeconds(secondsFromDeadline));
        var coordinator = CreateCoordinator(context, timeProvider: clock);
        var request = CreateOwnerCancellation(seeded, await GetOrderVersionAsync(DatabaseName, seeded.OrderId));

        // The client can read an eligible Order, then send the same version after time has passed.
        clock.UtcNow = deadline.AddSeconds(-1);
        var queries = new V3TenantOwnerSurveyOrderQueries(context, clock);
        var clientOrder = await queries.GetByIdAsync(seeded.TenantId, seeded.OrderId, CancellationToken.None);
        Assert.NotNull(clientOrder);
        Assert.True(clientOrder.CanCancelDirectly);
        Assert.Equal(request.ExpectedOrderVersion, clientOrder.OrderVersion);
        Assert.Equal(deadline, clientOrder.CancellationDeadlineAt);

        clock.UtcNow = deadline.AddSeconds(secondsFromDeadline);
        var result = await coordinator.CancelOrderAsync(request);
        Assert.Equal(allowed, result.Success);
        if (allowed)
        {
            clock.UtcNow = deadline.AddSeconds(1);
            Assert.Equal(result, await coordinator.CancelOrderAsync(request));
            Assert.Equal(0m, result.RefundAmount);
            Assert.Equal(100_000m, result.RetainedAmount);
        }
        else
        {
            Assert.Equal(CancellationDomainErrorCodes.OwnerCancellationDeadlinePassed, result.ErrorCode);
            Assert.Equal(deadline, result.CancellationDeadlineAt);
        }

        var order = await context.Set<SurveyOrder>().AsNoTracking().SingleAsync(row => row.Id == seeded.OrderId);
        var appointment = await context.Set<SurveyAppointment>().AsNoTracking()
            .SingleAsync(row => row.SurveyOrderId == seeded.OrderId);
        var deposit = await context.Set<SurveyDepositObligation>().AsNoTracking()
            .SingleAsync(row => row.Id == seeded.ObligationId);
        Assert.Equal(captureStart, order.LastOwnerConfirmedCaptureStartAt);
        Assert.Equal(allowed ? SurveyOrderStatus.Cancelled : SurveyOrderStatus.ReadyForCapture, order.Status);
        Assert.Equal(allowed ? SurveyAppointmentStatus.Cancelled : SurveyAppointmentStatus.Confirmed, appointment.Status);
        Assert.Equal(allowed ? SurveyDepositObligationStatus.Cancelled : SurveyDepositObligationStatus.Satisfied, deposit.Status);
        if (!allowed)
            Assert.Equal(request.ExpectedOrderVersion, order.Version);
        await AssertCancellationFactsAsync(seeded.OrderId, allowed ? 1 : 0);
    }

    [Theory]
    [InlineData(false, 24, true)]
    [InlineData(true, 24, false)]
    [InlineData(true, 0, true)]
    public async Task OwnerCancellationWithNoRecordedStartChecksConfirmedCaptureOnlyWhenCutoffEnabled(
        bool confirmed, int cutoffHours, bool allowed)
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: confirmed ? SurveyOrderStatus.ReadyForCapture : SurveyOrderStatus.AwaitingAppointment,
            hasConfirmedAppointment: confirmed, ownerCancellationCutoffHours: cutoffHours);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var request = CreateOwnerCancellation(seeded, await GetOrderVersionAsync(DatabaseName, seeded.OrderId));

        var result = await coordinator.CancelOrderAsync(request);
        Assert.Equal(allowed, result.Success);
        if (!allowed)
        {
            Assert.Equal(CancellationDomainErrorCodes.OwnerCancellationScheduleInconsistent, result.ErrorCode);
            Assert.Null(result.CancellationDeadlineAt);
        }

        var order = await context.Set<SurveyOrder>().AsNoTracking().SingleAsync(row => row.Id == seeded.OrderId);
        Assert.Null(order.LastOwnerConfirmedCaptureStartAt);
        Assert.Equal(allowed ? SurveyOrderStatus.Cancelled : SurveyOrderStatus.ReadyForCapture, order.Status);
        await AssertCancellationFactsAsync(seeded.OrderId, allowed ? 1 : 0);
    }

    [Fact]
    public async Task Scenario03T10CustomerBeforeCaptureAndOperationalPostponementRefundFullDeposit()
    {
        // 1. Customer before capture cancellation
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, serviceCode: "MAP");
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var prepared = await PrepareCaptureAsync(seeded, coordinator);
        Assert.Equal(CaptureAttemptStatus.Planned.ToString(), prepared.Status);

        var ownerCancelVer = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var request = new CancelCaptureOrderRequest(
            seeded.OrderId,
            ownerCancelVer,
            seeded.OwnerUserId,
            seeded.OwnerUserId,
            CaptureCancellationDecisionKind.CustomerBeforeCapture,
            0m,
            null,
            "OWNER_PRE_FLIGHT_CANCEL",
            "Owner cancelled before flight",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "owner-cancel-fp");
        var ownerCancelRes = await coordinator.CancelOrderAsync(request);

        Assert.True(ownerCancelRes.Success, ownerCancelRes.ErrorMessage);
        Assert.Equal(ownerCancelRes, await coordinator.CancelOrderAsync(request));
        var newOperation = await coordinator.CancelOrderAsync(request with
        {
            OperationId = Guid.NewGuid(),
            ExpectedOrderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId)
        });
        Assert.False(newOperation.Success);
        Assert.Equal("CANCELLATION_VERSION_CONFLICT", newOperation.ErrorCode);

        await using var verifyCtx = CreateContext(DatabaseName);
        var attempt = await verifyCtx.Set<CaptureAttempt>().SingleAsync(item => item.Id == prepared.AttemptId);
        Assert.Equal(CaptureAttemptStatus.Cancelled, attempt.Status);
        Assert.Null(attempt.StartedAt);
        var decision = await verifyCtx.Set<SurveyCancellationDecision>()
            .SingleAsync(d => d.SurveyOrderId == seeded.OrderId);

        Assert.Equal(0m, decision.RefundAmount);
        Assert.Equal(100000m, decision.RetainedAmount);

        var retention = await verifyCtx.Set<CancellationRetention>()
            .AsNoTracking()
            .SingleAsync(r => r.CancellationDecisionId == decision.Id);
        Assert.Equal(100000m, retention.Amount);
        Assert.Equal(0, await verifyCtx.Set<SurveyRefundObligation>().CountAsync(r => r.SurveyOrderId == seeded.OrderId));
    }

    [Theory]
    [InlineData("COMBO", SurveyOrderStatus.ReadyForCapture)]
    [InlineData("MAP", SurveyOrderStatus.AwaitingAppointment)]
    public async Task OwnerCancellationAfterHistoricFlightRequiresReview(
        string serviceCode, SurveyOrderStatus expectedStatus)
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, serviceCode: serviceCode);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var prepared = await PrepareCaptureAsync(seeded, coordinator);
        var mission = await context.Set<DroneMission>().SingleAsync(item => item.Id == prepared.MissionId);
        using var checklist = JsonDocument.Parse("{}");
        mission.CompletePreflight(Guid.NewGuid(), "1.0", checklist, true,
            "Preflight pass", seeded.ManagerUserId, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync();

        var started = await coordinator.StartFlightAsync(new StartCaptureFlightRequest(
            seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
            prepared.AttemptId, prepared.Version, prepared.MissionId,
            seeded.ManagerUserId, Guid.NewGuid(), Guid.NewGuid(), "start-fp"));
        Assert.True(started.Success, started.ErrorMessage);

        if (serviceCode == "COMBO")
        {
            var ended = await coordinator.EndFlightAsync(new EndCaptureFlightRequest(
                seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                prepared.AttemptId, started.Version, seeded.ManagerUserId, Guid.NewGuid(),
                DateTimeOffset.UtcNow, "mapping-flight-receipt", Guid.NewGuid(), "end-fp"));
            Assert.True(ended.Success, ended.ErrorMessage);

            // Seed the persisted cancellation inputs after mapping acceptance and disease scheduling.
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE survey.capture_attempts SET status = 'ACCEPTED' WHERE id = {prepared.AttemptId};
                UPDATE survey.survey_orders SET status = 'READY_FOR_CAPTURE' WHERE id = {seeded.OrderId};
                """);
        }
        else
        {
            var failed = await coordinator.RecordFlightFailureAsync(new RecordFlightFailureRequest(
                seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                prepared.AttemptId, started.Version, seeded.ManagerUserId, Guid.NewGuid(), DateTimeOffset.UtcNow,
                "Flight stopped due to weather", "Incident report", Guid.NewGuid(), "failure-fp"));
            Assert.True(failed.Success, failed.ErrorMessage);

            var now = DateTimeOffset.UtcNow;
            var drone = await context.Set<Drone>().SingleAsync(item => item.Id == seeded.DroneId);
            drone.CompleteMaintenance(now, nextMaintenanceAt: null);
            await context.SaveChangesAsync();

            var reflight = await coordinator.CreateQualityReflightAsync(new CreateQualityReflightRequest(
                seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                prepared.AttemptId, failed.Version, seeded.DroneId, now.AddHours(4), now.AddHours(6),
                seeded.ManagerUserId, Guid.NewGuid(), "Weather requires a replacement flight",
                "Incident report", Guid.NewGuid(), "reflight-fp"));
            Assert.True(reflight.Success, reflight.ErrorMessage);
            var successor = await context.Set<CaptureAttempt>().AsNoTracking()
                .SingleAsync(item => item.Id == reflight.SuccessorAttemptId);
            Assert.Equal(CaptureAttemptStatus.Planned, successor.Status);
            Assert.Null(successor.StartedAt);
        }

        var owner = new TestExecutionContext(seeded.OwnerUserId, seeded.TenantId);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var request = new CancelCaptureOrderRequest(
            seeded.OrderId, orderVersion, seeded.OwnerUserId, seeded.OwnerUserId,
            CaptureCancellationDecisionKind.CustomerBeforeCapture, 0m, null,
            "OWNER_REQUESTED_CANCELLATION", "Owner requests review", owner.CorrelationId,
            Guid.NewGuid(), "owner-cancel-fp");
        var cancellation = await coordinator.CancelOrderAsync(request);
        Assert.False(cancellation.Success);
        Assert.Equal("ADMIN_DECISION_REQUIRED", cancellation.ErrorCode);

        // The controller uses this lifecycle action to return 202 for ADMIN_DECISION_REQUIRED.
        var actions = new V3OrderLifecycleActions(context, owner, TimeProvider.System);
        var queued = await actions.RequestCancellationAsync(
            request.OrderId, orderVersion, request.OperationId, request.ReasonCode, request.ReasonDescription,
            CancellationToken.None);
        Assert.True(queued.IsSuccess, queued.IsFailure ? queued.Error.Description : null);
        Assert.Equal(request.OperationId, queued.Value.RequestId);
        var replay = await actions.RequestCancellationAsync(
            request.OrderId, orderVersion, request.OperationId, request.ReasonCode, request.ReasonDescription,
            CancellationToken.None);
        Assert.True(replay.IsSuccess);
        Assert.Equal(queued.Value.RequestId, replay.Value.RequestId);
        var duplicate = await actions.RequestCancellationAsync(
            request.OrderId, orderVersion, Guid.NewGuid(), request.ReasonCode, request.ReasonDescription,
            CancellationToken.None);
        Assert.True(duplicate.IsFailure);
        Assert.Equal("SurveyLifecycle.Conflict", duplicate.Error.Code);

        var order = await context.Set<SurveyOrder>().AsNoTracking().SingleAsync(item => item.Id == seeded.OrderId);
        Assert.Equal(expectedStatus, order.Status);
        Assert.Equal(orderVersion, order.Version);
        var historicalAttempt = await context.Set<CaptureAttempt>().AsNoTracking()
            .SingleAsync(item => item.Id == prepared.AttemptId);
        Assert.NotNull(historicalAttempt.StartedAt);
        Assert.Equal(serviceCode == "COMBO" ? CaptureAttemptStatus.Accepted : CaptureAttemptStatus.FlightFailed,
            historicalAttempt.Status);
        var ownerOrder = await new V3TenantOwnerSurveyOrderQueries(context, TimeProvider.System)
            .GetByIdAsync(seeded.TenantId, seeded.OrderId, CancellationToken.None);
        Assert.NotNull(ownerOrder);
        Assert.False(ownerOrder.CanCancelDirectly);
        Assert.False(await context.Set<SurveyCancellationDecision>().AnyAsync(item => item.SurveyOrderId == order.Id));
        Assert.False(await context.Set<SurveyRefundObligation>().AnyAsync(item => item.SurveyOrderId == order.Id));
        var requestCount = await context.Database.SqlQuery<int>($"""
            SELECT COUNT(*)::integer AS "Value" FROM survey.v3_cancellation_requests WHERE order_id = {order.Id}
            """).SingleAsync();
        Assert.Equal(1, requestCount);
    }

    [Fact]
    public async Task CompletedOrderRejectsNewCancellation()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.Completed);
        await using var context = CreateContext(DatabaseName);
        var result = await CreateCoordinator(context).CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
            seeded.OwnerUserId, seeded.OwnerUserId, CaptureCancellationDecisionKind.CustomerBeforeCapture,
            0m, null, "OWNER_REQUESTED_CANCELLATION", "Owner requests cancellation", Guid.NewGuid(),
            Guid.NewGuid(), "cancel-fp"));

        Assert.False(result.Success);
        Assert.Equal("CANCELLATION_VERSION_CONFLICT", result.ErrorCode);
    }

    [Fact]
    public async Task Scenario03T10OperationalPostponementHasZeroRetention()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, isSatisfiedDeposit: true, hasConfirmedAppointment: true);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);

        var cancelVer = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var cancelRes = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            cancelVer,
            seeded.AdminUserId,
            seeded.AdminUserId,
            CaptureCancellationDecisionKind.OperationalPostponement,
            0m,
            null,
            "WEATHER_POSTPONEMENT",
            "Severe rainstorm prevents flight within season",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "weather-cancel-fp"));

        Assert.True(cancelRes.Success, cancelRes.ErrorMessage);

        await using var verifyCtx = CreateContext(DatabaseName);
        var decision = await verifyCtx.Set<SurveyCancellationDecision>()
            .SingleAsync(d => d.SurveyOrderId == seeded.OrderId);

        Assert.Equal(0m, decision.RefundAmount);
        Assert.Equal(100000m, decision.RetainedAmount);

        var retention = await verifyCtx.Set<CancellationRetention>()
            .AsNoTracking()
            .SingleAsync(r => r.CancellationDecisionId == decision.Id);
        Assert.Equal(100000m, retention.Amount);
    }

    [Fact]
    public async Task Scenario03T10ServiceFailureReturnsFullDeposit()
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: true);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);

        var result = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            orderVersion,
            seeded.AdminUserId,
            seeded.AdminUserId,
            CaptureCancellationDecisionKind.ServiceFailure,
            0m,
            null,
            "SERVICE_FAILURE",
            "Platform could not provide the contracted capture service",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "service-failure-fp"));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(0m, result.RefundAmount);
        Assert.Equal(100000m, result.RetainedAmount);

        await using var verifyContext = CreateContext(DatabaseName);
        var retention = await verifyContext.Set<CancellationRetention>()
            .AsNoTracking()
            .SingleAsync(value => value.SurveyOrderId == seeded.OrderId);
        Assert.Equal(100000m, retention.Amount);
        Assert.Equal(0, await verifyContext.Set<SurveyRefundObligation>()
            .CountAsync(value => value.SurveyOrderId == seeded.OrderId));
    }

    [Theory]
    [InlineData(1, "FreeReschedule")]
    [InlineData(0, "AdminReviewRequired")]
    public async Task Scenario03T10NoShowUsesPinnedFreeAllowance(
        int allowedFreeReschedules,
        string expectedDisposition)
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: true);
        await using (var connection = new NpgsqlConnection(BuildConnectionString(DatabaseName)))
        {
            await connection.OpenAsync();
            await ExecuteAsync(connection, $"""
                UPDATE survey.order_commercial_snapshots
                SET allowed_free_no_show_reschedules = {allowedFreeReschedules}
                WHERE survey_order_id = '{seeded.OrderId}';
                """);
        }

        await using var context = CreateContext(DatabaseName);
        var appointment = await context.Set<SurveyAppointment>()
            .AsNoTracking()
            .SingleAsync(value => value.SurveyOrderId == seeded.OrderId);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var operationId = Guid.NewGuid();
        var coordinator = CreateCoordinator(context);
        var result = await coordinator.RecordNoShowAsync(new RecordCaptureNoShowRequest(
            seeded.OrderId,
            orderVersion,
            appointment.Id,
            appointment.Version,
            seeded.ManagerUserId,
            DateTimeOffset.UtcNow,
            "Owner did not attend the confirmed capture window",
            "OPS-NO-SHOW-001",
            Guid.NewGuid(),
            operationId,
            $"no-show-{allowedFreeReschedules}"));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(expectedDisposition, result.Disposition);
        Assert.Equal(nameof(SurveyOrderStatus.AwaitingAppointment), result.OrderStatus);
        Assert.Equal(nameof(SurveyAppointmentStatus.RescheduleRequested), result.AppointmentStatus);

        await using var verifyContext = CreateContext(DatabaseName);
        var noShow = await verifyContext.Set<SurveyAppointmentNoShow>()
            .AsNoTracking()
            .SingleAsync(value => value.OperationId == operationId);
        Assert.Equal(1, noShow.OccurrenceIndex);
        Assert.Equal(expectedDisposition, noShow.Disposition.ToString());
    }

    [Fact]
    public async Task Scenario03T11CustomerAfterAcceptableCaptureRequiresAdminAndVerifiedApprovalEvidence()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, isSatisfiedDeposit: true, hasConfirmedAppointment: true);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);

        // Advance to flight completed
        var orderVerPrep = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var prepRes = await coordinator.PrepareAttemptAsync(new PrepareCaptureAttemptRequest(
            seeded.OrderId,
            orderVerPrep,
            seeded.ManagerUserId,
            seeded.DroneId,
            "prep-fp",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prep-fp"));
        Assert.True(prepRes.Success);

        var mission = await context.Set<DroneMission>().SingleAsync(m => m.Id == prepRes.MissionId);
        mission.CompletePreflight(
            Guid.NewGuid(), "1.0", JsonDocument.Parse("{}"), true,
            "Preflight pass", seeded.ManagerUserId, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync();

        var orderVerStart = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var startRes = await coordinator.StartFlightAsync(new StartCaptureFlightRequest(
            seeded.OrderId,
            orderVerStart,
            prepRes.AttemptId,
            prepRes.Version,
            prepRes.MissionId,
            seeded.ManagerUserId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "start-fp"));
        Assert.True(startRes.Success);

        var now = DateTimeOffset.UtcNow;
        var orderVerEnd = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var endRes = await coordinator.EndFlightAsync(new EndCaptureFlightRequest(
            seeded.OrderId,
            orderVerEnd,
            prepRes.AttemptId,
            startRes.Version,
            seeded.ManagerUserId,
            Guid.NewGuid(),
            now,
            "receipt-ok",
            Guid.NewGuid(),
            "end-fp"));
        Assert.True(endRes.Success);

        // Add real media asset and freeze manifest
        var asset = MediaAsset.Create(
            Guid.NewGuid(),
            seeded.TenantId,
            seeded.FarmId,
            "minio",
            $"captures/{prepRes.AttemptId}/image-001.jpg",
            $"s3://agridrone-test/captures/{prepRes.AttemptId}/image-001.jpg",
            MediaType.Image,
            "image/jpeg",
            2048,
            new string('e', 64),
            seeded.ManagerUserId,
            now);

        var missionMedia = MissionMedia.Create(
            prepRes.MissionId,
            asset.Id,
            MissionMediaRole.RawImage,
            now,
            now);

        context.Set<MediaAsset>().Add(asset);
        context.Set<MissionMedia>().Add(missionMedia);
        await context.SaveChangesAsync();

        await SeedCaptureTelemetryAsync(context, prepRes.MissionId, seeded.ManagerUserId);
        var orderVerFreeze = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var freezeRes = await coordinator.FreezeInputManifestAsync(new FreezeCaptureInputManifestRequest(
            seeded.OrderId,
            orderVerFreeze,
            prepRes.AttemptId,
            endRes.Version,
            prepRes.MissionId,
            seeded.ManagerUserId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "freeze-fp"));
        Assert.True(freezeRes.Success);

        var processingJobId = Assert.IsType<Guid>(freezeRes.ProcessingJobId);

        var orderVerApprove = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var approveRes = await coordinator.ApproveInputAsync(new ApproveCaptureInputRequest(
            seeded.OrderId,
            orderVerApprove,
            prepRes.AttemptId,
            freezeRes.Version,
            freezeRes.ManifestId,
            freezeRes.ManifestFingerprint,
            processingJobId,
            seeded.ManagerUserId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "approve-fp",
            "Quality pass"));
        Assert.True(approveRes.Success);

        // 1. Manager cannot make CustomerAfterAcceptableCapture decision (System Admin only)
        var orderVerMgr = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var managerCancelRes = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            orderVerMgr,
            seeded.ManagerUserId,
            seeded.ManagerUserId,
            CaptureCancellationDecisionKind.CustomerAfterAcceptableCapture,
            100000m,
            approveRes.ApprovalId,
            "MGR_ABORT",
            "Manager attempted admin cancellation decision",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "mgr-cancel-fp"));

        Assert.False(managerCancelRes.Success);
        Assert.Equal("ADMIN_DECISION_REQUIRED", managerCancelRes.ErrorCode);

        // 2. Admin cancellation with deposit retention
        var orderVerAdmin = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var adminCancelRes = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            orderVerAdmin,
            seeded.AdminUserId,
            seeded.AdminUserId,
            CaptureCancellationDecisionKind.CustomerAfterAcceptableCapture,
            100000m,
            approveRes.ApprovalId,
            "ADMIN_ABORT",
            "Admin cancelled post-capture with policy deposit retention",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "admin-cancel-fp"));

        Assert.True(adminCancelRes.Success, adminCancelRes.ErrorMessage);

        await using var verifyCtx = CreateContext(DatabaseName);
        var postCaptureDecision = await verifyCtx.Set<SurveyCancellationDecision>()
            .SingleAsync(d => d.SurveyOrderId == seeded.OrderId);

        Assert.Equal(0m, postCaptureDecision.RefundAmount);
        Assert.Equal(100000m, postCaptureDecision.RetainedAmount);
    }

    [Fact]
    public async Task Scenario03T11RefundCapEnforcesActiveReservationsAndCompletedRefunds()
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: true);
        var fixtureTime = DateTimeOffset.UtcNow.AddMinutes(-3);
        var orderVer = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);

        // Seed an active pending refund reservation of 40,000 VND against the existing 100,000 VND deposit receipt
        await using (var seedCtx = CreateContext(DatabaseName))
        {
            var snapshot = await seedCtx.Set<SurveyOrderCommercialSnapshot>()
                .AsNoTracking()
                .SingleAsync(s => s.SurveyOrderId == seeded.OrderId);
            var terms = PinnedCancellationPolicyTerms.Create(
                snapshot.CancellationPolicyId,
                snapshot.CancellationPolicyVersionNumber,
                snapshot.RefundableBeforeCapture,
                snapshot.RetainDepositAfterCapture,
                snapshot.AllowedFreeNoShowReschedules,
                operationalPostponementRefundable: true,
                serviceFailureRefundable: true);
            var priorDecision = SurveyCancellationDecision.Create(
                Guid.CreateVersion7(),
                seeded.OrderId,
                orderVer,
                seeded.OwnerUserId,
                seeded.OwnerUserId,
                terms,
                CancellationDecisionKind.CustomerBeforeCapture,
                "PRIOR_RESERVATION",
                "Prior refund reservation fixture",
                confirmedReceiptsAmount: 100_000m,
                completedRefundsAmount: 0m,
                activeRefundReservationsAmount: 0m,
                pinnedDepositAmount: 100_000m,
                retainedAmount: 100_000m,
                refundAmount: 0m,
                currency: "VND",
                payloadFingerprint: "prior-reservation-fp",
                createdAt: fixtureTime,
                operationId: Guid.NewGuid());
            var pendingRefund = SurveyRefundObligation.Create(
                Guid.CreateVersion7(),
                seeded.OrderId,
                seeded.TenantId,
                SurveyRefundOriginKind.CancellationReturn,
                priorDecision.Id,
                40_000m,
                "VND",
                fixtureTime);
            seedCtx.AddRange(priorDecision, pendingRefund);
            await seedCtx.SaveChangesAsync();
        }

        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);

        // Cancel order: total available unreserved = 100,000 - 40,000 = 60,000 VND
        var cancelRes = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            orderVer,
            seeded.OwnerUserId,
            seeded.OwnerUserId,
            CaptureCancellationDecisionKind.CustomerBeforeCapture,
            0m,
            null,
            "CANCELLATION_CAP",
            "Customer cancelled; refund/retention must respect active reservation cap",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "cancel-cap-fp"));

        Assert.True(cancelRes.Success, cancelRes.ErrorMessage);
        Assert.Equal(0m, cancelRes.RefundAmount);
        Assert.Equal(60000m, cancelRes.RetainedAmount);

        // Now test REFUND_RECONCILIATION_HOLD when total completed refunds exceed receipts
        var overSeeded = await SeedV3OrderGraphAsync(DatabaseName, isSatisfiedDeposit: false, hasConfirmedAppointment: true);
        var overOrderVer = await GetOrderVersionAsync(DatabaseName, overSeeded.OrderId);
        await using (var overSeedCtx = CreateContext(DatabaseName))
        {
            var snapshot = await overSeedCtx.Set<SurveyOrderCommercialSnapshot>()
                .AsNoTracking()
                .SingleAsync(s => s.SurveyOrderId == overSeeded.OrderId);
            var terms = PinnedCancellationPolicyTerms.Create(
                snapshot.CancellationPolicyId,
                snapshot.CancellationPolicyVersionNumber,
                snapshot.RefundableBeforeCapture,
                snapshot.RetainDepositAfterCapture,
                snapshot.AllowedFreeNoShowReschedules,
                operationalPostponementRefundable: true,
                serviceFailureRefundable: true);
            var receipt = SurveyFundingReceipt.Create(
                Guid.CreateVersion7(),
                overSeeded.TenantId,
                overSeeded.OrderId,
                overSeeded.ObligationId,
                "sepay",
                $"tx-over-{Guid.NewGuid():N}",
                50_000m,
                "VND",
                $"REF-{Guid.NewGuid():N}",
                "fp",
                fixtureTime,
                fixtureTime);
            var priorOverDecision = SurveyCancellationDecision.Create(
                Guid.CreateVersion7(),
                overSeeded.OrderId,
                overOrderVer,
                overSeeded.OwnerUserId,
                overSeeded.OwnerUserId,
                terms,
                CancellationDecisionKind.CustomerBeforeCapture,
                "PRIOR_OVER_REFUND",
                "Prior completed refund fixture",
                confirmedReceiptsAmount: 50_000m,
                completedRefundsAmount: 0m,
                activeRefundReservationsAmount: 0m,
                pinnedDepositAmount: 100_000m,
                retainedAmount: 50_000m,
                refundAmount: 0m,
                currency: "VND",
                payloadFingerprint: "prior-over-refund-fp",
                createdAt: fixtureTime,
                operationId: Guid.NewGuid());
            var completedOverRefund = SurveyRefundObligation.Create(
                Guid.CreateVersion7(),
                overSeeded.OrderId,
                overSeeded.TenantId,
                SurveyRefundOriginKind.CancellationReturn,
                priorOverDecision.Id,
                80_000m,
                "VND",
                fixtureTime);
            completedOverRefund.MarkReserved(fixtureTime);
            completedOverRefund.MarkExecuting(fixtureTime);
            completedOverRefund.MarkCompleted(fixtureTime);
            overSeedCtx.AddRange(receipt, priorOverDecision, completedOverRefund);
            await overSeedCtx.SaveChangesAsync();
        }

        await using var overContext = CreateContext(DatabaseName);
        var overCoordinator = CreateCoordinator(overContext);

        var overCancelRes = await overCoordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            overSeeded.OrderId,
            overOrderVer,
            overSeeded.OwnerUserId,
            overSeeded.OwnerUserId,
            CaptureCancellationDecisionKind.CustomerBeforeCapture,
            0m,
            null,
            "OVER_REFUND_FAIL",
            "Hold when reservations exceed receipts",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "over-hold-fp"));

        Assert.False(overCancelRes.Success);
        Assert.Equal("REFUND_RECONCILIATION_HOLD", overCancelRes.ErrorCode);
    }

    [Fact]
    public async Task Scenario03T11MissingQualityProofFailsCustomerAfterAcceptableCapture()
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: true);

        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var orderVer = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);

        // Attempting CustomerAfterAcceptableCapture with non-existent input approval evidence
        var fakeApprovalEvidenceId = Guid.NewGuid();
        var cancelRes = await coordinator.CancelOrderAsync(new CancelCaptureOrderRequest(
            seeded.OrderId,
            orderVer,
            seeded.AdminUserId,
            seeded.AdminUserId,
            CaptureCancellationDecisionKind.CustomerAfterAcceptableCapture,
            100000m,
            fakeApprovalEvidenceId,
            "MISSING_PROOF",
            "Admin cannot retain deposit without verified input approval proof",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "missing-proof-fp"));

        Assert.False(cancelRes.Success);
        Assert.Equal("INPUT_APPROVAL_NOT_FOUND", cancelRes.ErrorCode);
    }

    private async Task<PrepareCaptureAttemptResult> PrepareCaptureAsync(
        V3OrderTestGraph seeded, ISurveyCaptureExecutionCoordinator coordinator)
    {
        var prepared = await coordinator.PrepareAttemptAsync(new PrepareCaptureAttemptRequest(
            seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
            seeded.ManagerUserId, seeded.DroneId, "Prepare capture",
            Guid.NewGuid(), Guid.NewGuid(), "prepare-fp"));
        Assert.True(prepared.Success, prepared.ErrorMessage);
        return prepared;
    }

    private async Task AssertCancellationFactsAsync(Guid orderId, int count)
    {
        await using var context = CreateContext(DatabaseName);
        Assert.Equal(count, await context.Set<SurveyCancellationDecision>().CountAsync(row => row.SurveyOrderId == orderId));
        Assert.Equal(count, await context.Set<CancellationRetention>().CountAsync(row => row.SurveyOrderId == orderId));
        Assert.Equal(0, await context.Set<SurveyRefundObligation>().CountAsync(row => row.SurveyOrderId == orderId));
        Assert.False(await context.Database.SqlQuery<Guid>($"""
            SELECT request_id AS "Value" FROM survey.v3_cancellation_requests WHERE order_id = {orderId}
            """).AnyAsync());
    }
}
