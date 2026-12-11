using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Orders;

public sealed record ManagerOrderAssignmentActionView(
    Guid AssignmentId,
    Guid SurveyOrderId,
    uint OrderVersion,
    string OrderStatus,
    Guid SystemManagerProfileId,
    string AssignmentStatus,
    string ManagerAvailability,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? RejectedAt,
    DateTimeOffset? CheckedOutAt,
    DateTimeOffset UpdatedAt,
    bool IsReplay);

public interface IManagerOrderAssignmentCoordinator
{
    Task<Result<ManagerOrderAssignmentActionView>> AcceptOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string? note,
        CancellationToken cancellationToken = default);

    Task<Result<ManagerOrderAssignmentActionView>> DeclineOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<Result<ManagerOrderAssignmentActionView>> CheckoutOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string? note,
        CancellationToken cancellationToken = default);
}
