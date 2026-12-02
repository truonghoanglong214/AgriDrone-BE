using AgriDrone.Modules.Plants.Application.Features.GetPlantLifecycleHistory;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Plants.Application.Abstractions.Queries;

internal interface IPlantLifecycleQueries
{
    Task<Result<PlantLifecycleHistoryResponse>> GetHistoryAsync(
        Guid farmId,
        Guid plantId,
        CancellationToken cancellationToken = default);
}
