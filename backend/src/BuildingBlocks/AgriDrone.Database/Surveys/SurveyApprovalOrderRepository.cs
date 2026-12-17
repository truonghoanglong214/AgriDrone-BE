using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SurveyApprovalOrderRepository(
    SurveyApprovalDbContext context)
    : ISurveyOrderRepository
{
    public Task<SurveyOrder?> GetBySurveyRequestIdAsync(
        Guid surveyRequestId,
        CancellationToken cancellationToken = default) =>
        context.SurveyOrders.SingleOrDefaultAsync(
            order => order.SurveyRequestId == surveyRequestId,
            cancellationToken);

    public void Add(SurveyOrder surveyOrder)
    {
        ArgumentNullException.ThrowIfNull(surveyOrder);
        context.EnsureApprovalTransaction();
        context.SurveyOrders.Add(surveyOrder);
    }

    public void AddCommercialSnapshot(SurveyOrderCommercialSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        context.EnsureApprovalTransaction();
        context.SurveyOrderCommercialSnapshots.Add(snapshot);
    }

    public void AddDepositObligation(SurveyDepositObligation obligation)
    {
        ArgumentNullException.ThrowIfNull(obligation);
        context.EnsureApprovalTransaction();
        context.SurveyDepositObligations.Add(obligation);
    }

    public void AddStateHistory(OrderStateHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        context.EnsureApprovalTransaction();
        context.OrderStateHistories.Add(history);
    }

    public void AddManagerAssignment(SurveyOrderManagerAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        context.EnsureApprovalTransaction();
        context.SurveyOrderManagerAssignments.Add(assignment);
    }
}
