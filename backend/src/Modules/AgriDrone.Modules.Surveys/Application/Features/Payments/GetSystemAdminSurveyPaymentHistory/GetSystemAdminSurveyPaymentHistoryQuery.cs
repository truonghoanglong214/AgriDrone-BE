using AgriDrone.Modules.Surveys.Application.Features.Payments.GetSurveyPaymentHistory;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Payments.GetSystemAdminSurveyPaymentHistory;

public sealed record GetSystemAdminSurveyPaymentHistoryQuery(
    Guid SurveyOrderId,
    ContractScope? RequiredScope = null)
    : IRequest<Result<SurveyPaymentHistoryResponse>>;
