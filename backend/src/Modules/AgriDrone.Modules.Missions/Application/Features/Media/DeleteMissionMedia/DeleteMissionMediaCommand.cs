using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Media.DeleteMissionMedia;

public sealed record DeleteMissionMediaCommand(
    Guid TenantId,
    Guid FarmId,
    Guid MissionId,
    IReadOnlyList<Guid> MediaAssetIds) : IRequest<Result<DeleteMissionMediaResult>>;
