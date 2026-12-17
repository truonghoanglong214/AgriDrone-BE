using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Orders.GetAssignedSurveyOrders;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Pagination;
using Xunit;

namespace AgriDrone.UnitTests.Application.Surveys;

public sealed class GetAssignedSurveyOrdersQueryHandlerTests
{
    [Fact]
    public async Task HandleReturnsOnlyTheCurrentManagersAssignedOrders()
    {
        var actorId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var appointmentStartAt = new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);
        var appointmentEndAt = appointmentStartAt.AddHours(1);
        var preferredStartAt = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var preferredEndAt = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
        const string rescheduleReason = "Hôm đó trời mưa, xin dời sang tuần sau";
        var queries = new FakeQueries(new PagedResult<SystemManagerSurveyOrderItem>(
            [new SystemManagerSurveyOrderItem(
                orderId,
                "SO-001",
                Guid.NewGuid(),
                Guid.NewGuid(),
                "FARM-01",
                "Farm 01",
                Guid.NewGuid(),
                "MAP",
                "Mapping",
                SurveyOrderStatus.AwaitingAppointment,
                3,
                true,
                null,
                null,
                null,
                Guid.NewGuid(),
                2,
                SurveyAppointmentStatus.RescheduleRequested,
                appointmentStartAt.AddDays(-1),
                appointmentStartAt.AddHours(-1),
                SurveyAppointmentPurpose.Capture,
                appointmentStartAt,
                appointmentEndAt,
                preferredStartAt,
                preferredEndAt,
                rescheduleReason)],
            1,
            20,
            1));
        var handler = new GetAssignedSurveyOrdersQueryHandler(
            queries,
            new FakeExecutionContext(actorId));

        var result = await handler.Handle(
            new GetAssignedSurveyOrdersQuery(
                SurveyOrderStatus.AwaitingAppointment),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(actorId, queries.ActorId);
        Assert.Equal(SurveyOrderStatus.AwaitingAppointment,
            queries.Filter?.Status);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal(orderId, item.SurveyOrderId);
        Assert.Equal((uint)3, item.OrderVersion);
        Assert.Equal(SurveyAppointmentStatus.RescheduleRequested, item.CurrentAppointmentStatus);
        Assert.Equal(appointmentStartAt, item.CurrentAppointmentStartAt);
        Assert.Equal(appointmentEndAt, item.CurrentAppointmentEndAt);
        Assert.Equal(preferredStartAt, item.PreferredStartAt);
        Assert.Equal(preferredEndAt, item.PreferredEndAt);
        Assert.Equal(rescheduleReason, item.CurrentAppointmentRescheduleReason);
    }

    [Fact]
    public async Task HandleReturnsForbiddenWhenManagerProfileCannotOperate()
    {
        var queries = new FakeQueries(response: null);
        var handler = new GetAssignedSurveyOrdersQueryHandler(
            queries,
            new FakeExecutionContext(Guid.NewGuid()));

        var result = await handler.Handle(
            new GetAssignedSurveyOrdersQuery(null),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(SurveyOrderError.ForbiddenCode, result.Error.Code);
    }

    private sealed class FakeQueries(
        PagedResult<SystemManagerSurveyOrderItem>? response)
        : ISystemManagerSurveyOrderQueries
    {
        public Guid? ActorId { get; private set; }
        public SystemManagerSurveyOrderFilter? Filter { get; private set; }

        public Task<PagedResult<SystemManagerSurveyOrderItem>?> GetAssignedAsync(
            Guid actorId,
            SystemManagerSurveyOrderFilter filter,
            PagedRequest page,
            CancellationToken cancellationToken = default)
        {
            ActorId = actorId;
            Filter = filter;
            return Task.FromResult(response);
        }
    }

    private sealed class FakeExecutionContext(Guid actorId) : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId => actorId;
        public Guid CorrelationId { get; } = Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }
}
