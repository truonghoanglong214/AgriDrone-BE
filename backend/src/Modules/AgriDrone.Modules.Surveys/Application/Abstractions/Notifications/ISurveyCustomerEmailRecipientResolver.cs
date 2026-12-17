using System.Data.Common;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;

public sealed record SurveyCustomerEmailContext(
    string Email,
    string DisplayName,
    string OrderNumber,
    string FarmName,
    string ServiceName,
    Guid? TenantId);

public interface ISurveyCustomerEmailRecipientResolver
{
    Task<SurveyCustomerEmailContext?> ResolveForOrderAsync(
        Guid orderId,
        DbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<SurveyCustomerEmailContext?> ResolveForQualityRefundAsync(
        Guid refundCaseId,
        DbTransaction? transaction = null,
        CancellationToken cancellationToken = default);
}
