namespace AgriDrone.Modules.Surveys.Application.Abstractions.Requests;

public sealed record NewCustomerEmailCheckResult(
    bool HasActiveTenantOwner,
    bool HasPendingOwnerInvitation);

public interface INewCustomerDuplicateCheckQuery
{
    Task<NewCustomerEmailCheckResult> CheckEmailAsync(
        string normalizedEmail,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default);
}
