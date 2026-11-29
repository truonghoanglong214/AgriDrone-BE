using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.GetAssignedFarmOperationalContext;

public sealed record GetAssignedFarmOperationalContextQuery(
    Guid FarmId,
    Guid? SurveyOrderId = null,
    bool AllowAssignedOrderRead = false)
    : IRequest<Result<FarmOperationalContextResponse>>;
