using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Messaging.Validation;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Infrastructure.Queries;
using AgriDrone.SharedInfrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using Xunit;

namespace AgriDrone.UnitTests.Integration;

public sealed class V3OrderPlanningContractTests
{
    [Fact]
    public void CaptureMutationContractsKeepServerTimesOutAndRequireOperationIdentity()
    {
        Assert.Null(typeof(StartCaptureFlightRequest).GetProperty("StartedAt"));
        Assert.Null(typeof(ApproveCaptureInputRequest).GetProperty("ApprovedAt"));
        Assert.Null(typeof(CreateQualityReflightRequest).GetProperty("CreatedAt"));
        Assert.Null(typeof(CancelCaptureOrderRequest).GetProperty("CancelledAt"));

        var mutationTypes = new[]
        {
            typeof(PrepareCaptureAttemptRequest),
            typeof(StartCaptureFlightRequest),
            typeof(EndCaptureFlightRequest),
            typeof(RecordFlightFailureRequest),
            typeof(ApproveCaptureInputRequest),
            typeof(CreateQualityReflightRequest),
            typeof(CancelCaptureOrderRequest)
        };

        foreach (var mutationType in mutationTypes)
        {
            Assert.Equal(typeof(Guid), mutationType.GetProperty("OperationId")?.PropertyType);
            Assert.Equal(typeof(string), mutationType.GetProperty("PayloadFingerprint")?.PropertyType);
        }
    }

    [Fact]
    public async Task BaselineCanBePreparedBeforePaidServiceIsReady()
    {
        var orderId = Guid.NewGuid();
        var source = new FakeQuery(orderId);
        var planning = new SurveyOrderMissionPlanningQuery(source);

        var prepared = await planning.GetAsync(orderId);
        var paid = await planning.GetForPurposeAsync(orderId, MissionPurpose.PlantHealth);

        Assert.NotNull(prepared);
        Assert.True(prepared.IsReadyForOperations);
        Assert.True(prepared.RequiresBaselineMapping);
        Assert.Equal(source.BaselineStart, prepared.AppointmentStartAt);
        Assert.NotNull(paid);
        Assert.False(paid.IsReadyForOperations);
        Assert.Equal("PaymentNotConfirmed", paid.ReadinessFailureCode);
    }

    [Fact]
    public async Task PlanningPreservesApprovedBoundaryAndSelectedZones()
    {
        var orderId = Guid.NewGuid();
        var boundaryId = Guid.NewGuid();
        var zones = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var appointment = new DateTimeOffset(2026, 10, 10, 2, 0, 0, TimeSpan.Zero);
        var source = new SurveyOrderOperationalContextV3(
            orderId, Guid.NewGuid(), Guid.NewGuid(), "PLANT_HEALTH", "PLANT_HEALTH",
            nameof(MissionPurpose.PlantHealth), "ReadyForPaidService", 1,
            boundaryId, Guid.NewGuid(), false, 100, Guid.NewGuid(), 10m,
            "VND", 1000m, Guid.NewGuid(), "PaidService", appointment,
            appointment.AddHours(1), "Confirmed", Guid.NewGuid(), "Confirmed",
            Guid.NewGuid(), null, true, [], appointment, zones);

        var planning = new SurveyOrderMissionPlanningQuery(new SingleContextQuery(source));
        var context = await planning.GetAsync(orderId);

        Assert.NotNull(context);
        Assert.Equal(boundaryId, context.FarmBoundaryVersionId);
        Assert.Equal(zones, context.ScopeZoneIds);
    }

    [Fact]
    public async Task UnpaidRepeatOrderCannotBePlannedOrScheduled()
    {
        var orderId = Guid.NewGuid();
        var appointment = new DateTimeOffset(2026, 10, 10, 2, 0, 0, TimeSpan.Zero);
        var source = new SurveyOrderOperationalContextV3(
            orderId, Guid.NewGuid(), Guid.NewGuid(), "PLANT_HEALTH", "PLANT_HEALTH",
            nameof(MissionPurpose.PlantHealth), "AwaitingPayment", 1,
            Guid.NewGuid(), Guid.NewGuid(), false, 100, Guid.NewGuid(), 10m,
            "VND", 1000m, Guid.NewGuid(), "PaidService", appointment,
            appointment.AddHours(1), "Confirmed", Guid.NewGuid(), "Pending",
            Guid.NewGuid(), null, false,
            ["OrderNotEligible", "PaymentNotConfirmed"], appointment);

        var planning = new SurveyOrderMissionPlanningQuery(new SingleContextQuery(source));
        var context = await planning.GetAsync(orderId);

        Assert.NotNull(context);
        Assert.False(context.IsEligibleForPlanning);
        Assert.False(context.IsReadyForOperations);
        Assert.False(context.IsReadyToSchedule);
        Assert.False(context.RequiresBaselineMapping);
    }

    [Theory]
    [InlineData(true, "Paid", null, true)]
    [InlineData(true, "Pending", null, false)]
    [InlineData(false, "Paid", "Pending", false)]
    public async Task FollowUpPlanningUsesThePaymentRequiredByTheOrder(
        bool postFlightSettlement, string depositStatus, string? finalPaymentStatus, bool canSchedule)
    {
        var orderId = Guid.NewGuid();
        var start = new DateTimeOffset(2026, 11, 16, 2, 0, 0, TimeSpan.Zero);
        var source = new SurveyOrderOperationalContextV3(
            orderId, Guid.NewGuid(), Guid.NewGuid(), "PLANT_HEALTH", "PLANT_HEALTH",
            nameof(MissionPurpose.PlantHealth), canSchedule ? "ReadyForPaidService" : "AwaitingBaselineDeposit",
            1, Guid.NewGuid(), Guid.NewGuid(), false, 20, null, null, null, null,
            Guid.NewGuid(), "PaidService", start, start.AddHours(1), "Confirmed",
            null, finalPaymentStatus, Guid.NewGuid(), null, canSchedule,
            canSchedule ? [] : ["PaymentNotConfirmed"], start,
            DepositPaymentStatus: depositStatus, PostFlightSettlement: postFlightSettlement);

        var planning = new SurveyOrderMissionPlanningQuery(new SingleContextQuery(source));
        var context = await planning.GetAsync(orderId);

        Assert.NotNull(context);
        Assert.False(context.RequiresBaselineMapping);
        Assert.Equal(canSchedule, context.IsEligibleForPlanning);
        Assert.Equal(canSchedule, context.IsReadyToSchedule);
    }

    [Fact]
    public async Task UnverifiedBoundaryCannotBeUsedForMissionPlanning()
    {
        var orderId = Guid.NewGuid();
        var source = new SurveyOrderOperationalContextV3(
            orderId, Guid.NewGuid(), Guid.NewGuid(), "PLANT_HEALTH", "PLANT_HEALTH",
            nameof(MissionPurpose.PlantHealth), "PendingBoundaryVerification", 1,
            null, null, true, null, null, null, null, null,
            null, null, null, null, null, null, null,
            Guid.NewGuid(), null, false,
            ["OrderNotEligible", "BoundaryNotApproved", "ScopeNotConfirmed"],
            DateTimeOffset.UtcNow);

        var planning = new SurveyOrderMissionPlanningQuery(new SingleContextQuery(source));
        var context = await planning.GetAsync(orderId);

        Assert.NotNull(context);
        Assert.False(context.IsEligibleForPlanning);
        Assert.False(context.IsReadyToSchedule);
    }

    private sealed class FakeQuery(Guid orderId) : ISurveyOrderOperationalContextV3Query
    {
        public DateTimeOffset BaselineStart { get; } =
            new(2026, 10, 10, 2, 0, 0, TimeSpan.Zero);

        public Task<SurveyOrderOperationalContextV3?> GetAsync(
            Guid surveyOrderId, string requestedMissionPurpose,
            CancellationToken cancellationToken = default)
        {
            if (surveyOrderId != orderId)
                return Task.FromResult<SurveyOrderOperationalContextV3?>(null);

            var baseline = requestedMissionPurpose == nameof(MissionPurpose.BaselineMapping);
            SurveyOrderOperationalContextV3 context = new(
                orderId, Guid.NewGuid(), Guid.NewGuid(), "PLANT_HEALTH", "PLANT_HEALTH",
                requestedMissionPurpose, "BaselineReady", 1,
                Guid.NewGuid(), null, true, null, null, null, null, null,
                baseline ? Guid.NewGuid() : null,
                baseline ? "BaselineMapping" : null,
                baseline ? BaselineStart : null,
                baseline ? BaselineStart.AddHours(1) : null,
                baseline ? "Confirmed" : null,
                null, null, Guid.NewGuid(), null, baseline,
                baseline ? [] : ["PaymentNotConfirmed"], BaselineStart);
            return Task.FromResult<SurveyOrderOperationalContextV3?>(context);
        }
    }

    private sealed class SingleContextQuery(SurveyOrderOperationalContextV3 context)
        : ISurveyOrderOperationalContextV3Query
    {
        public Task<SurveyOrderOperationalContextV3?> GetAsync(
            Guid surveyOrderId, string requestedMissionPurpose,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<SurveyOrderOperationalContextV3?>(
                surveyOrderId == context.SurveyOrderId ? context : null);
    }
}
