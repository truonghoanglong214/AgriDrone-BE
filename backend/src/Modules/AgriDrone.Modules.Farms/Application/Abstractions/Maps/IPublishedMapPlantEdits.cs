using AgriDrone.Modules.Farms.Application.Features.Maps.ReviewMappingCandidate;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;

namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IPublishedMapPlantEdits
{
    Task<Guid?> FindTargetPlantIdAsync(
        Guid farmId, Guid farmBaseMapVersionId, MappingCandidate candidate, CancellationToken cancellationToken);

    Task ApplyAsync(
        ReviewMappingCandidateCommand command,
        MappingCandidate candidate,
        Guid actorId,
        Guid? matchedPlantId,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}
