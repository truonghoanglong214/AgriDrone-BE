using AgriDrone.Modules.Plants.Application.Abstractions.Queries;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;

internal sealed class GetPlantLifecycleHistoryQueryHandler(
    IPlantLifecycleQueries plantLifecycleQueries)
    : IRequestHandler<GetPlantLifecycleHistoryQuery, Result<PlantLifecycleHistoryResponse>>
{
    public Task<Result<PlantLifecycleHistoryResponse>> Handle(
        GetPlantLifecycleHistoryQuery request,
        CancellationToken cancellationToken) =>
        plantLifecycleQueries.GetHistoryAsync(request.FarmId, request.PlantId, cancellationToken);
}
