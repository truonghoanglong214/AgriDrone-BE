using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Database;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Surveys.Application.Abstractions.Appointments;
using AgriDrone.Modules.Surveys.Application.Features.Appointments.ConfirmSurveyAppointment;
using AgriDrone.Modules.Surveys.Application.Features.Appointments.ProposeSurveyAppointment;
using AgriDrone.Modules.Surveys.Application.Features.Appointments.RequestSurveyAppointmentReschedule;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Messaging;
using AgriDrone.SharedInfrastructure.Messaging.Outbox;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V303H2AppointmentRaceTests : V303H2IntegrationTestBase
{
    private static readonly string[] ConfirmConflictCodes =
    [
        SurveyOrderError.VersionConflictCode,
        SurveyAppointmentError.VersionConflictCode,
        SurveyAppointmentError.PersistenceConflictCode,
        SurveyOrderError.InvalidTransitionCode
    ];

    public V303H2AppointmentRaceTests() : base("v303h2_appt")
    {
    }

    [Fact]
    public async Task FailedPreflightCanBePostponedAndPreparedAgainWithTheSameChecklistDefinition()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, hasRecordedConfirmedCaptureStart: true);
        await using var context = CreateContext(DatabaseName);
        var coordinator = CreateCoordinator(context);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var preparation = new PrepareCaptureAttemptRequest(
            seeded.OrderId, orderVersion, seeded.ManagerUserId, seeded.DroneId,
            null, Guid.NewGuid(), Guid.NewGuid(), "first-capture");
        var first = await coordinator.PrepareAttemptAsync(preparation);
        Assert.True(first.Success, first.ErrorMessage);

        var originalAppointment = await context.Set<SurveyAppointment>().AsNoTracking()
            .SingleAsync(appointment => appointment.SurveyOrderId == seeded.OrderId);
        var originalDeposit = await context.Set<SurveyDepositObligation>().AsNoTracking()
            .SingleAsync(deposit => deposit.Id == seeded.ObligationId);
        var mission = await context.Set<DroneMission>().SingleAsync(value => value.Id == first.MissionId);
        var firstMissionCode = mission.MissionCode;
        using var items = JsonDocument.Parse("""[{"key":"weather"}]""");
        var definition = PreflightChecklistDefinition.CreateActive(
            "DRONE_PRE_FLIGHT", 1, items, seeded.ManagerUserId, DateTimeOffset.UtcNow);
        context.Add(definition);
        var failedChecklist = SaveChecklist(mission, suitable: false);
        await context.SaveChangesAsync();

        var request = new PostponeCaptureAfterPreflightFailureRequest(
            seeded.OrderId, first.AttemptId, originalAppointment.Id, orderVersion, first.Version,
            originalAppointment.Version, mission.Version, seeded.ManagerUserId, Guid.NewGuid(),
            Guid.NewGuid(), "Weather was unsuitable");
        var forbidden = await coordinator.PostponeAfterPreflightFailureAsync(
            request with { ActorId = seeded.OwnerUserId });
        Assert.Equal("MANAGER_FORBIDDEN", forbidden.ErrorCode);
        var stale = await coordinator.PostponeAfterPreflightFailureAsync(
            request with { ExpectedMissionVersion = mission.Version + 1 });
        Assert.Equal("CAPTURE_VERSION_CONFLICT", stale.ErrorCode);
        var interrupted = await CreateCoordinator(context, new ThrowAtCheckpointProbe(SurveyCaptureCheckpoint.AfterSaveBeforeCommit))
            .PostponeAfterPreflightFailureAsync(request);
        Assert.Equal("PREFLIGHT_POSTPONEMENT_CONFLICT", interrupted.ErrorCode);

        var postponed = await coordinator.PostponeAfterPreflightFailureAsync(request);
        Assert.True(postponed.Success, postponed.ErrorMessage);
        Assert.False(postponed.IsReplay);

        var order = await context.Set<SurveyOrder>().AsNoTracking().SingleAsync(value => value.Id == seeded.OrderId);
        var attempt = await context.Set<CaptureAttempt>().AsNoTracking().SingleAsync(value => value.Id == first.AttemptId);
        var appointment = await context.Set<SurveyAppointment>().AsNoTracking()
            .SingleAsync(value => value.Id == originalAppointment.Id);
        var closedMission = await context.Set<DroneMission>().AsNoTracking().SingleAsync(value => value.Id == first.MissionId);
        Assert.Equal(SurveyOrderStatus.AwaitingAppointment, order.Status);
        Assert.Equal(originalAppointment.ProposedStartAt, order.LastOwnerConfirmedCaptureStartAt);
        Assert.Equal(CaptureAttemptStatus.Cancelled, attempt.Status);
        Assert.Equal($"MISSION_PREFLIGHT:{failedChecklist.ClientOperationId}", attempt.CancellationEvidenceReference);
        Assert.Equal(MissionStatus.Cancelled, closedMission.Status);
        Assert.Equal(SurveyAppointmentStatus.RescheduleRequested, appointment.Status);

        var managerScheduling = CreateSchedulingServices(DatabaseName, seeded.ManagerUserId);
        await using var managerContext = managerScheduling.DbContext;
        var proposalCommand = new ProposeSurveyAppointmentCommand(
            seeded.OrderId, SurveyAppointmentPurpose.Capture,
            appointment.ProposedStartAt, appointment.ProposedEndAt,
            order.Version, appointment.Id, appointment.Version, ContractScope.V3);
        var sameDate = await managerScheduling.ProposeHandler.Handle(proposalCommand, CancellationToken.None);
        Assert.True(sameDate.IsFailure);
        Assert.Equal("SurveyAppointment.PreflightPostponementRequiresLaterDate", sameDate.Error.Code);

        var proposal = await managerScheduling.ProposeHandler.Handle(proposalCommand with
        {
            ProposedStartAt = appointment.ProposedStartAt.AddDays(1),
            ProposedEndAt = appointment.ProposedEndAt.AddDays(1)
        }, CancellationToken.None);
        Assert.True(proposal.IsSuccess, proposal.IsFailure ? proposal.Error.Description : null);
        Assert.Equal(appointment.Id, proposal.Value.PreviousAppointmentId);

        var ownerScheduling = CreateSchedulingServices(DatabaseName, seeded.OwnerUserId);
        await using var ownerContext = ownerScheduling.DbContext;
        var confirmed = await ownerScheduling.ConfirmHandler.Handle(new ConfirmSurveyAppointmentCommand(
            seeded.OrderId, proposal.Value.AppointmentId, proposal.Value.OrderVersion,
            proposal.Value.AppointmentVersion, ContractScope.V3), CancellationToken.None);
        Assert.True(confirmed.IsSuccess, confirmed.IsFailure ? confirmed.Error.Description : null);
        Assert.Equal(SurveyOrderStatus.ReadyForCapture, confirmed.Value.OrderStatus);

        var replacement = await coordinator.PrepareAttemptAsync(preparation with
        {
            ExpectedOrderVersion = confirmed.Value.OrderVersion,
            OperationId = Guid.NewGuid(),
            PayloadFingerprint = "replacement-capture"
        });
        Assert.True(replacement.Success, replacement.ErrorMessage);
        Assert.Equal(first.AttemptIndex + 1, replacement.AttemptIndex);
        Assert.NotEqual(first.AttemptId, replacement.AttemptId);
        var newMission = await context.Set<DroneMission>().SingleAsync(value => value.Id == replacement.MissionId);
        Assert.NotEqual(firstMissionCode, newMission.MissionCode);
        Assert.Null(newMission.PreflightOperationId);
        SaveChecklist(newMission, suitable: true);
        await context.SaveChangesAsync();

        var passedPreflight = await coordinator.PostponeAfterPreflightFailureAsync(request with
        {
            AttemptId = replacement.AttemptId,
            AppointmentId = confirmed.Value.AppointmentId,
            ExpectedOrderVersion = confirmed.Value.OrderVersion,
            ExpectedAttemptVersion = replacement.Version,
            ExpectedAppointmentVersion = confirmed.Value.AppointmentVersion,
            ExpectedMissionVersion = newMission.Version,
            OperationId = Guid.NewGuid()
        });
        Assert.Equal("PREFLIGHT_FAILURE_REQUIRED", passedPreflight.ErrorCode);

        var replay = await coordinator.PostponeAfterPreflightFailureAsync(request);
        Assert.Equal(postponed with { IsReplay = true }, replay);
        var changedPayload = await coordinator.PostponeAfterPreflightFailureAsync(
            request with { Reason = "A different reason" });
        Assert.Equal("OPERATION_CONFLICT", changedPayload.ErrorCode);

        var checklist = await context.Set<MissionPreflightChecklist>().AsNoTracking()
            .SingleAsync(value => value.Id == failedChecklist.Id);
        Assert.Equal(MissionPreflightChecklistStatus.Completed, checklist.Status);
        Assert.False(checklist.Responses.RootElement.GetProperty("weather").GetBoolean());
        var deposit = await context.Set<SurveyDepositObligation>().AsNoTracking()
            .SingleAsync(value => value.Id == seeded.ObligationId);
        Assert.Equal(originalDeposit.SatisfiedAt, deposit.SatisfiedAt);
        Assert.Equal(originalDeposit.AllocatedAmount, deposit.AllocatedAmount);
        Assert.True(deposit.IsSatisfied);

        MissionPreflightChecklist SaveChecklist(DroneMission value, bool suitable)
        {
            var operationId = Guid.NewGuid();
            var now = DateTimeOffset.UtcNow;
            using var answers = JsonSerializer.SerializeToDocument(new { weather = suitable });
            value.CompletePreflight(operationId, "v1", answers, suitable, null, seeded.ManagerUserId, now);
            var completed = MissionPreflightChecklist.Complete(value.Id, definition, operationId,
                answers, null, null, seeded.ManagerUserId, now, now);
            context.Add(completed);
            return completed;
        }
    }

    [Fact]
    public async Task OwnerConfirmedCaptureStartChangesOnlyWhenOwnerConfirmsReplacement()
    {
        const int cutoffHours = 24;
        var clock = new TestClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddDays(1));
        var firstStart = clock.UtcNow.AddHours(26);
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName, initialStatus: SurveyOrderStatus.AwaitingAppointment, hasConfirmedAppointment: false,
            ownerCancellationCutoffHours: cutoffHours, proposedCaptureStartAt: firstStart);

        await using var context = CreateContext(DatabaseName);
        var managerId = await context.Set<SystemManagerProfile>().Where(p => p.UserId == seeded.ManagerUserId)
            .Select(p => p.Id).SingleAsync();
        var policy = await context.Set<ManagerFlightDeadlinePolicy>().SingleAsync(p => p.EffectiveTo == null);
        var assignment = SurveyOrderManagerAssignment.CreateAssigned(
            Guid.NewGuid(), seeded.OrderId, seeded.TenantId, seeded.FarmId, managerId,
            seeded.AdminUserId, Guid.NewGuid(), "Seasonal survey", clock.UtcNow,
            policy.Id, 3, policy.TimeZoneId);
        assignment.Accept(Guid.NewGuid(), null, clock.UtcNow);
        context.Add(assignment);
        await context.SaveChangesAsync();
        context.Entry(assignment).State = EntityState.Detached;

        Task<SurveyOrderManagerAssignment> ReadAssignmentAsync() =>
            context.Set<SurveyOrderManagerAssignment>().AsNoTracking().SingleAsync(a => a.Id == assignment.Id);

        Assert.Null((await ReadAssignmentAsync()).CurrentFlightDeadlineAt);
        var firstProposal = await context.Set<SurveyAppointment>().AsNoTracking()
            .SingleAsync(row => row.SurveyOrderId == seeded.OrderId);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        Assert.Null((await ReadOrderAsync()).LastOwnerConfirmedCaptureStartAt);

        var owner = CreateSchedulingServices(DatabaseName, seeded.OwnerUserId, clock);
        await using var ownerContext = owner.DbContext;
        var firstConfirmation = await owner.ConfirmHandler.Handle(new ConfirmSurveyAppointmentCommand(
            seeded.OrderId, firstProposal.Id, orderVersion, firstProposal.Version, ContractScope.V3), CancellationToken.None);
        Assert.True(firstConfirmation.IsSuccess, firstConfirmation.Error.Description);
        Assert.NotEqual(orderVersion, firstConfirmation.Value.OrderVersion);
        Assert.Equal(firstStart, (await ReadOrderAsync()).LastOwnerConfirmedCaptureStartAt);

        Assert.Equal(ManagerFlightDeadlineCalculator.Calculate(firstStart, 3).DeadlineAtUtc,
            (await ReadAssignmentAsync()).CurrentFlightDeadlineAt);
        clock.UtcNow = firstStart.AddHours(-cutoffHours).AddMinutes(1);
        var reschedule = await owner.RescheduleHandler.Handle(new RequestSurveyAppointmentRescheduleCommand(
            seeded.OrderId, firstProposal.Id, "Owner needs a later appointment",
            firstConfirmation.Value.OrderVersion, firstConfirmation.Value.AppointmentVersion, ContractScope.V3),
            CancellationToken.None);
        Assert.True(reschedule.IsSuccess, reschedule.Error.Description);
        Assert.Equal(firstStart, (await ReadOrderAsync()).LastOwnerConfirmedCaptureStartAt);

        var coordinator = CreateCoordinator(context, timeProvider: clock);
        var whileRescheduling = await coordinator.CancelOrderAsync(
            CreateOwnerCancellation(seeded, reschedule.Value.OrderVersion));
        Assert.Equal(CancellationDomainErrorCodes.OwnerCancellationDeadlinePassed, whileRescheduling.ErrorCode);
        Assert.Equal(firstStart.AddHours(-cutoffHours), whileRescheduling.CancellationDeadlineAt);

        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        Assert.Null((await ReadAssignmentAsync()).CurrentFlightDeadlineAt);
        var replacementStart = firstStart.AddMonths(3);
        var manager = CreateSchedulingServices(DatabaseName, seeded.ManagerUserId, clock);
        await using var managerContext = manager.DbContext;
        var replacement = await manager.ProposeHandler.Handle(new ProposeSurveyAppointmentCommand(
            seeded.OrderId, SurveyAppointmentPurpose.Capture, replacementStart, replacementStart.AddHours(4),
            reschedule.Value.OrderVersion, firstProposal.Id, reschedule.Value.AppointmentVersion, ContractScope.V3),
            CancellationToken.None);
        Assert.True(replacement.IsSuccess, replacement.Error.Description);
        Assert.Equal(firstStart, (await ReadOrderAsync()).LastOwnerConfirmedCaptureStartAt);
        var original = await context.Set<SurveyAppointment>().AsNoTracking().SingleAsync(row => row.Id == firstProposal.Id);
        Assert.Equal(SurveyAppointmentStatus.Superseded, original.Status);

        var whileProposed = await coordinator.CancelOrderAsync(
            CreateOwnerCancellation(seeded, replacement.Value.OrderVersion));
        Assert.Equal(CancellationDomainErrorCodes.OwnerCancellationDeadlinePassed, whileProposed.ErrorCode);
        Assert.Equal(firstStart.AddHours(-cutoffHours), whileProposed.CancellationDeadlineAt);
        var ownerOrder = await new V3TenantOwnerSurveyOrderQueries(context, clock)
            .GetByIdAsync(seeded.TenantId, seeded.OrderId, CancellationToken.None);
        Assert.NotNull(ownerOrder);
        Assert.False(ownerOrder.CanCancelDirectly);
        Assert.Equal(firstStart.AddHours(-cutoffHours), ownerOrder.CancellationDeadlineAt);
        Assert.Equal(replacementStart.AddHours(-cutoffHours), ownerOrder.ProposedAppointmentCancellationDeadlineAt);
        Assert.False(await context.Set<SurveyCancellationDecision>().AnyAsync(row => row.SurveyOrderId == seeded.OrderId));
        Assert.False(await context.Set<SurveyRefundObligation>().AnyAsync(row => row.SurveyOrderId == seeded.OrderId));

        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        var secondConfirmation = await owner.ConfirmHandler.Handle(new ConfirmSurveyAppointmentCommand(
            seeded.OrderId, replacement.Value.AppointmentId, replacement.Value.OrderVersion,
            replacement.Value.AppointmentVersion, ContractScope.V3), CancellationToken.None);
        Assert.True(secondConfirmation.IsSuccess, secondConfirmation.Error.Description);
        Assert.Equal(replacementStart, (await ReadOrderAsync()).LastOwnerConfirmedCaptureStartAt);
        Assert.Equal(ManagerFlightDeadlineCalculator.Calculate(replacementStart, 3).DeadlineAtUtc,
            (await ReadAssignmentAsync()).CurrentFlightDeadlineAt);

        var cancelled = await coordinator.CancelOrderAsync(CreateOwnerCancellation(seeded, secondConfirmation.Value.OrderVersion));
        Assert.True(cancelled.Success, cancelled.ErrorMessage);
        Assert.Equal(0m, cancelled.RefundAmount);
        Assert.Equal(100_000m, cancelled.RetainedAmount);
        var cancelledOrder = await ReadOrderAsync();
        Assert.Equal(SurveyOrderStatus.Cancelled, cancelledOrder.Status);
        Assert.Equal(replacementStart, cancelledOrder.LastOwnerConfirmedCaptureStartAt);
        Assert.Equal(1, await context.Set<SurveyCancellationDecision>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));
        Assert.Equal(1, await context.Set<CancellationRetention>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));
        Assert.Equal(0, await context.Set<SurveyRefundObligation>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));

        Task<SurveyOrder> ReadOrderAsync() =>
            context.Set<SurveyOrder>().AsNoTracking().SingleAsync(row => row.Id == seeded.OrderId);
    }

    [Fact]
    public async Task OwnerConfirmationAndCancellationCommitOnlyOneOutcomeForTheSameOrderVersion()
    {
        const int cutoffHours = 24;
        var clock = new TestClock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddDays(1));
        var captureStart = clock.UtcNow.AddHours(2);
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName, initialStatus: SurveyOrderStatus.AwaitingAppointment, hasConfirmedAppointment: false,
            ownerCancellationCutoffHours: cutoffHours, proposedCaptureStartAt: captureStart);

        await using var verify = CreateContext(DatabaseName);
        var proposal = await verify.Set<SurveyAppointment>().AsNoTracking().SingleAsync(row => row.SurveyOrderId == seeded.OrderId);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var confirmCommand = new ConfirmSurveyAppointmentCommand(
            seeded.OrderId, proposal.Id, orderVersion, proposal.Version, ContractScope.V3);
        var cancelRequest = CreateOwnerCancellation(seeded, orderVersion);
        using var barrier = new BarrierCaptureProbe(2);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var confirmTask = Task.Run(async () =>
        {
            var owner = CreateSchedulingServices(DatabaseName, seeded.OwnerUserId, clock);
            await using var ownerContext = owner.DbContext;
            barrier.SignalAndWait(timeout.Token);
            return await owner.ConfirmHandler.Handle(confirmCommand, timeout.Token);
        });
        var cancelTask = Task.Run(async () =>
        {
            await using var context = CreateContext(DatabaseName);
            return await CreateCoordinator(context, barrier, timeProvider: clock).CancelOrderAsync(cancelRequest, timeout.Token);
        });
        await Task.WhenAll(confirmTask, cancelTask);
        var confirmation = await confirmTask;
        var cancellation = await cancelTask;
        Assert.True(confirmation.IsSuccess ^ cancellation.Success,
            $"Confirmation: {confirmation.Error.Code}; cancellation: {cancellation.ErrorCode}.");

        var order = await verify.Set<SurveyOrder>().AsNoTracking().SingleAsync(row => row.Id == seeded.OrderId);
        var appointment = await verify.Set<SurveyAppointment>().AsNoTracking().SingleAsync(row => row.Id == proposal.Id);
        Assert.Equal(confirmation.IsSuccess ? SurveyOrderStatus.ReadyForCapture : SurveyOrderStatus.Cancelled, order.Status);
        Assert.Equal(confirmation.IsSuccess ? SurveyAppointmentStatus.Confirmed : SurveyAppointmentStatus.Cancelled, appointment.Status);
        Assert.Equal(confirmation.IsSuccess ? captureStart : null, order.LastOwnerConfirmedCaptureStartAt);
        if (confirmation.IsSuccess)
        {
            Assert.Contains(cancellation.ErrorCode, CancelConflictCodes);
            var freshCancellation = await CreateCoordinator(verify, timeProvider: clock).CancelOrderAsync(
                CreateOwnerCancellation(seeded, order.Version));
            Assert.Equal(CancellationDomainErrorCodes.OwnerCancellationDeadlinePassed, freshCancellation.ErrorCode);
            Assert.Equal(captureStart.AddHours(-cutoffHours), freshCancellation.CancellationDeadlineAt);
        }
        else
        {
            Assert.Contains(confirmation.Error.Code, ConfirmConflictCodes);
        }

        var expectedFacts = cancellation.Success ? 1 : 0;
        Assert.Equal(expectedFacts, await verify.Set<SurveyCancellationDecision>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));
        Assert.Equal(expectedFacts, await verify.Set<CancellationRetention>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));
        Assert.Equal(0, await verify.Set<SurveyRefundObligation>().CountAsync(row => row.SurveyOrderId == seeded.OrderId));
    }

    [Fact]
    public async Task Scenario03T03ConcurrentAppointmentConfirmAndRescheduleSerializesWithOptimisticLock()
    {
        // 1. Seed Order with a proposed appointment
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: false);

        await using var verifyCtx = CreateContext(DatabaseName);
        var appointment = await verifyCtx.Set<SurveyAppointment>()
            .AsNoTracking()
            .SingleAsync(a => a.SurveyOrderId == seeded.OrderId);

        Assert.Equal(SurveyAppointmentStatus.Proposed, appointment.Status);

        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var appointmentVersion = appointment.Version;

        // 2. Prepare 2 concurrent commands:
        //    Task A: Confirm appointment by Owner
        //    Task B: Request reschedule by Owner with the same initial version
        var confirmCmd = new ConfirmSurveyAppointmentCommand(
            seeded.OrderId,
            appointment.Id,
            orderVersion,
            appointmentVersion,
            ContractScope.V3);

        var rescheduleCmd = new RequestSurveyAppointmentRescheduleCommand(
            seeded.OrderId,
            appointment.Id,
            "Owner prefers afternoon slot",
            orderVersion,
            appointmentVersion,
            ContractScope.V3);

        var confirmTask = Task.Run(async () =>
        {
            var services = CreateSchedulingServices(DatabaseName, seeded.OwnerUserId);
            return await services.ConfirmHandler.Handle(confirmCmd, CancellationToken.None);
        });

        var rescheduleTask = Task.Run(async () =>
        {
            var services = CreateSchedulingServices(DatabaseName, seeded.OwnerUserId);
            return await services.RescheduleHandler.Handle(rescheduleCmd, CancellationToken.None);
        });

        await Task.WhenAll(confirmTask, rescheduleTask);

        var confirmResult = await confirmTask;
        var rescheduleResult = await rescheduleTask;

        // Exactly one operation can win under row lock and version serialization
        Assert.False(confirmResult.IsSuccess && rescheduleResult.IsSuccess, "Both Confirm and Reschedule succeeded concurrently!");
        Assert.True(confirmResult.IsSuccess || rescheduleResult.IsSuccess, "Both operations failed!");

        if (confirmResult.IsSuccess)
        {
            Assert.True(rescheduleResult.IsFailure);
            Assert.True(rescheduleResult.Error.Code.Contains("Conflict") ||
                        rescheduleResult.Error.Code.Contains("InvalidTransition") ||
                        rescheduleResult.Error.Code.Contains("InvalidStatus"));
        }
        else
        {
            Assert.True(rescheduleResult.IsSuccess);
            Assert.True(confirmResult.IsFailure);
            Assert.True(confirmResult.Error.Code.Contains("Conflict") ||
                        confirmResult.Error.Code.Contains("InvalidTransition") ||
                        confirmResult.Error.Code.Contains("InvalidStatus"));
        }

        // Verify final appointment state in fresh context
        await using var checkCtx = CreateContext(DatabaseName);
        var finalAppt = await checkCtx.Set<SurveyAppointment>()
            .AsNoTracking()
            .SingleAsync(a => a.Id == appointment.Id);

        Assert.True(
            finalAppt.Status == SurveyAppointmentStatus.Confirmed ||
            finalAppt.Status == SurveyAppointmentStatus.RescheduleRequested);
    }

    [Fact]
    public async Task Scenario03T03ForeignUserCannotConfirmAppointment()
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: SurveyOrderStatus.ReadyForCapture,
            isSatisfiedDeposit: true,
            hasConfirmedAppointment: false);

        await using var verifyCtx = CreateContext(DatabaseName);
        var appointment = await verifyCtx.Set<SurveyAppointment>()
            .AsNoTracking()
            .SingleAsync(a => a.SurveyOrderId == seeded.OrderId);

        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var foreignUserId = Guid.NewGuid();

        var confirmCmd = new ConfirmSurveyAppointmentCommand(
            seeded.OrderId,
            appointment.Id,
            orderVersion,
            appointment.Version,
            ContractScope.V3);

        var services = CreateSchedulingServices(DatabaseName, foreignUserId);
        var result = await services.ConfirmHandler.Handle(confirmCmd, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("SurveyAppointment.Forbidden", result.Error.Code);
    }

    private static SchedulingServices CreateSchedulingServices(
        string databaseName, Guid actorId, TimeProvider? timeProvider = null)
    {
        var builder = new NpgsqlDataSourceBuilder(BuildConnectionString(databaseName));
        PostgreSqlEnumMappings.ConfigureDataSource(builder);
        var dataSource = builder.Build();

        var options = new DbContextOptionsBuilder<SurveyAppointmentSchedulingDbContext>()
            .UseNpgsql(dataSource, npgsql =>
            {
                npgsql.UseNetTopologySuite();
                PostgreSqlEnumMappings.ConfigureOptions(npgsql);
            })
            .Options;

        var dbContext = new SurveyAppointmentSchedulingDbContext(options);
        var repository = new SurveyAppointmentSchedulingRepository(dbContext);
        var clock = timeProvider ?? TimeProvider.System;
        var outbox = new SurveyAppointmentSchedulingOutbox(
            dbContext,
            new OutboxMessageFactory(new SystemTextJsonIntegrationMessageSerializer(), clock));
        var auditLogSink = new NoopAuditLogSink();
        var auditWriter = new AuditWriter();
        var execContext = new TestExecutionContext(actorId);

        var confirmHandler = new ConfirmSurveyAppointmentCommandHandler(
            dbContext,
            repository,
            outbox,
            auditWriter,
            execContext,
            clock);

        var rescheduleHandler = new RequestSurveyAppointmentRescheduleCommandHandler(
            dbContext,
            repository,
            outbox,
            auditWriter,
            execContext,
            clock);

        var proposeHandler = new ProposeSurveyAppointmentCommandHandler(
            dbContext,
            repository,
            outbox,
            auditWriter,
            execContext,
            clock);

        return new SchedulingServices(dbContext, confirmHandler, rescheduleHandler, proposeHandler);
    }

    private sealed record SchedulingServices(
        SurveyAppointmentSchedulingDbContext DbContext,
        ConfirmSurveyAppointmentCommandHandler ConfirmHandler,
        RequestSurveyAppointmentRescheduleCommandHandler RescheduleHandler,
        ProposeSurveyAppointmentCommandHandler ProposeHandler);
}
