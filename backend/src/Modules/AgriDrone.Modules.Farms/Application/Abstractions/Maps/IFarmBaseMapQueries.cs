using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;

namespace AgriDrone.Modules.Farms.Application.Abstractions.Maps;

internal interface IFarmBaseMapQueries
{
    Task<Farm?> FindFarmAsync(Guid farmId, CancellationToken cancellationToken);

    Task<FarmBaseMapVersion?> FindVersionAsync(Guid farmId, Guid versionId, CancellationToken cancellationToken);

    Task<List<FarmBaseMapVersion>> ListVersionsAsync(
        Guid farmId, IReadOnlyCollection<Guid> excludedOrderIds, bool includeDraft, bool newestFirst,
        CancellationToken cancellationToken);

    Task<FarmBaseMapVersion?> FindVisibleVersionAsync(
        Guid farmId, Guid versionId, IReadOnlyCollection<Guid> excludedOrderIds, CancellationToken cancellationToken);

    Task<bool> HasNonDraftVersionByIdsAsync(
        Guid farmId, Guid from, Guid to, CancellationToken cancellationToken);

    Task<bool> HasNonDraftVersionByNumbersAsync(
        Guid farmId, int from, int to, CancellationToken cancellationToken);

    Task<Guid[]> ListIntermediateVersionIdsAsync(
        Guid farmId, int fromVersionNumber, int toVersionNumber, CancellationToken cancellationToken);

    Task<FarmBaseMapVersion?> FindDraftAsync(
        Guid farmId, Guid tenantId, Guid? draftId, Guid? surveyOrderId,
        IReadOnlyCollection<Guid> excludedOrderIds, CancellationToken cancellationToken);

    Task<MappingCandidateBatch?> FindDraftBatchAsync(
        Guid farmId, Guid draftId, Guid surveyOrderId, CancellationToken cancellationToken);

    Task<MappingCandidateBatch?> FindValidationBatchAsync(
        Guid farmId, Guid draftId, CancellationToken cancellationToken);

    Task<FarmBoundary?> FindBoundaryAsync(Guid boundaryId, CancellationToken cancellationToken);

    Task<List<PoleCountRow>> GetDraftCandidateCountsAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<MissionInfoRow>> GetFarmMissionsAsync(Guid farmId, CancellationToken cancellationToken);

    Task<AreaRow?> GetApprovedBoundaryAreaAsync(Guid farmId, CancellationToken cancellationToken);

    Task<List<PoleCountRow>> GetAcceptedCandidateCountsAsync(Guid farmId, CancellationToken cancellationToken);

    Task<MissionInfoRow?> FindSourceMissionAsync(Guid missionId, CancellationToken cancellationToken);
}

internal sealed record PoleCountRow(Guid VersionId, int Count);

internal sealed record MissionInfoRow(Guid Id, string MissionCode, DateTimeOffset? StartedAt, DateTimeOffset? ScheduledAt);

internal sealed record AreaRow(double AreaHa);
