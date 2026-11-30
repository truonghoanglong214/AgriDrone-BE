using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.AutoMatchMappingCandidates;

public sealed record AutoMatchedItemDto(
    Guid CandidateId,
    string? TreeId,
    Guid MatchedPlantId,
    string MatchedPlantCode,
    int? RowIndex,
    int? ColumnIndex,
    double DistanceM);

public sealed record AutoMatchSummaryResponse(
    int TotalCandidates,
    int MatchedCount,
    int UnmatchedCount,
    IReadOnlyList<AutoMatchedItemDto> MatchedItems);

public sealed record AutoMatchMappingCandidatesCommand(
    Guid FarmId,
    Guid DraftId,
    double? DistanceThresholdM = null) : IRequest<Result<AutoMatchSummaryResponse>>;
