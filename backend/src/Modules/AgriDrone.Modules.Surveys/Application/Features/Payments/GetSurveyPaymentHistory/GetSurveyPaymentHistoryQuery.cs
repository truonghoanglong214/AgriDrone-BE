using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Payments.GetSurveyPaymentHistory;

public sealed record GetSurveyPaymentHistoryQuery(
    Guid SurveyOrderId,
    ContractScope? RequiredScope = null)
    : IRequest<Result<SurveyPaymentHistoryResponse>>;
