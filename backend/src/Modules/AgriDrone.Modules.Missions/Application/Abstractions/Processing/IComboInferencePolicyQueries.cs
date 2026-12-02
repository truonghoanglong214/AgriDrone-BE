using AgriDrone.Modules.Missions.Domain.Processing;

namespace AgriDrone.Modules.Missions.Application.Abstractions.Processing;

internal interface IComboInferencePolicyQueries
{
    Task<List<AiModelVersion>> ListActiveDiseaseDetectionModelsAsync(CancellationToken cancellationToken);
}
