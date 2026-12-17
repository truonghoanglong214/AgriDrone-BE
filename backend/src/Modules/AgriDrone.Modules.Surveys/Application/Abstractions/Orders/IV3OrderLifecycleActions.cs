using AgriDrone.SharedKernel.Application;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Orders;

public interface IV3OrderLifecycleActions
{
    Task<Result<V3CancellationRequestView>> RequestCancellationAsync(
        Guid orderId, uint expectedVersion, Guid operationId, string reasonCode, string? reasonDescription,
        CancellationToken cancellationToken);

    Task<Result<V3CancellationRequestView>> GetCancellationRequestAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Result<V3OrderManagerChangeView>> AssignManagerAsync(
        Guid orderId, uint expectedVersion, Guid operationId, Guid managerProfileId, string reason,
        CancellationToken cancellationToken);

    Task<Result<V3OrderManagerChangeView>> AssignManagerAsync(
        Guid orderId, uint expectedVersion, Guid operationId, Guid managerProfileId, string reason,
        int? flightDeadlineDays, CancellationToken cancellationToken);

    Task<Result<V3CancellationRefundTransferView>> RecordCancellationRefundTransferAsync(
        Guid orderId, Guid obligationId, Guid operationId, string transferReference, decimal amount,
        CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<V3CancellationRefundView>>> GetCancellationRefundsAsync(
        Guid orderId, CancellationToken cancellationToken);
}

public sealed record V3CancellationRequestView(
    Guid OrderId, Guid RequestId, Guid RequestedByUserId, string ReasonCode, string? ReasonDescription, DateTimeOffset CreatedAt);

public sealed record V3OrderManagerChangeView(
    Guid OrderId, Guid OperationId, Guid ManagerProfileId, uint OrderVersion,
    DateTimeOffset? FlightDeadlineAt = null, int? FlightDeadlineDays = null);

public sealed record V3CancellationRefundTransferView(
    Guid RefundObligationId, Guid OperationId, decimal Amount, DateTimeOffset RecordedAt);

public sealed record V3CancellationRefundView(
    Guid RefundObligationId, decimal Amount, string Currency, SurveyRefundObligationStatus Status, DateTimeOffset? CompletedAt);
