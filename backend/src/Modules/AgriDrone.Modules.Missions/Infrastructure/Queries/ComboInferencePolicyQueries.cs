using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Infrastructure.Queries;

internal sealed class ComboInferencePolicyQueries(MissionsDbContext dbContext) : IComboInferencePolicyQueries
{
    public Task<List<AiModelVersion>> ListActiveDiseaseDetectionModelsAsync(CancellationToken cancellationToken) =>
        dbContext.AiModelVersions
            .AsNoTracking()
            .Where(model => model.IsActive && model.ModelType == AiModelType.DiseaseDetection)
            .OrderBy(model => model.CreatedAt)
            .Take(2)
            .ToListAsync(cancellationToken);
}
