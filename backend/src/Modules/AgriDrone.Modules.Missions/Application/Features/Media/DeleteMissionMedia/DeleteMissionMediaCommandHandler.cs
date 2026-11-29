using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.Missions;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AgriDrone.Modules.Missions.Application.Features.Media.DeleteMissionMedia;

internal sealed class DeleteMissionMediaCommandHandler(
    IDroneMissionRepository missionRepository,
    MissionsDbContext dbContext,
    IObjectStorage objectStorage,
    IMissionsUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    ISystemManagerAccessService managerAccessService,
    TimeProvider timeProvider,
    ILogger<DeleteMissionMediaCommandHandler> logger)
    : IRequestHandler<DeleteMissionMediaCommand, Result<DeleteMissionMediaResult>>
{
    public async Task<Result<DeleteMissionMediaResult>> Handle(
        DeleteMissionMediaCommand request,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<DeleteMissionMediaResult>(
                MissionError.CurrentUserRequired());
        }

        if (request.MediaAssetIds is null || request.MediaAssetIds.Count == 0)
        {
            return Result.Failure<DeleteMissionMediaResult>(
                DeleteMissionMediaError.EmptyMediaIds());
        }

        var access = await managerAccessService.ResolveFarmAccessAsync(
            request.FarmId, cancellationToken);
        if (!access.IsAllowed || access.TenantId != request.TenantId ||
            access.FarmId != request.FarmId)
        {
            return Result.Failure<DeleteMissionMediaResult>(AppError.Forbidden(
                "MediaDelete.FarmAccessDenied", "The manager is not assigned to this Farm."));
        }

        var mission = await missionRepository.GetByIdAsync(
            request.MissionId,
            request.TenantId,
            request.FarmId,
            cancellationToken);

        if (mission is null)
        {
            return Result.Failure<DeleteMissionMediaResult>(
                MissionError.NotFound(request.MissionId));
        }

        if (mission.Status is not (
            MissionStatus.Uploading or
            MissionStatus.UploadFailed or
            MissionStatus.FlightCompleted))
        {
            return Result.Failure<DeleteMissionMediaResult>(
                DeleteMissionMediaError.MissionStatusNotAllowed(mission.Status));
        }

        var distinctIds = request.MediaAssetIds.Distinct().ToList();

        var mediaLinks = await dbContext.MissionMedia
            .Include(mm => mm.Media)
            .Where(mm => mm.MissionId == request.MissionId && distinctIds.Contains(mm.MediaId))
            .ToListAsync(cancellationToken);

        if (mediaLinks.Count == 0)
        {
            return Result.Failure<DeleteMissionMediaResult>(
                DeleteMissionMediaError.MediaNotFound());
        }

        var now = timeProvider.GetUtcNow();

        // 1. Thu thập storage URLs cần dọn dẹp sau khi commit DB thành công
        var storageUrisToDelete = mediaLinks
            .Where(link => !string.IsNullOrWhiteSpace(link.Media?.Url))
            .Select(link => link.Media!.Url)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 2. Đánh dấu MediaAsset là đã xóa (soft-delete) để không phá vỡ khóa ngoại và audit
        var deletedMediaIds = new List<Guid>();
        foreach (var link in mediaLinks)
        {
            if (link.Media is not null)
            {
                link.Media.MarkDeleted(now);
                deletedMediaIds.Add(link.MediaId);
            }
        }

        // 3. Xóa liên kết khỏi MissionMedia để loại khỏi chuyến bay hiện tại
        dbContext.MissionMedia.RemoveRange(mediaLinks);

        // 4. Dọn dẹp upload sessions tương ứng nếu có
        var uploadSessions = await dbContext.MediaUploadSessions
            .Where(s => s.MissionId == request.MissionId && distinctIds.Contains(s.MediaAssetId))
            .ToListAsync(cancellationToken);

        if (uploadSessions.Count > 0)
        {
            dbContext.MediaUploadSessions.RemoveRange(uploadSessions);
        }

        AddAudit(mission, deletedMediaIds, actorId, now);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (MissionConcurrencyException)
        {
            return Result.Failure<DeleteMissionMediaResult>(
                AppError.Conflict(
                    "MediaDelete.ConcurrentUpdate",
                    "A concurrent update occurred while deleting mission media."));
        }

        // 5. Dọn dẹp storage MinIO sau khi DB commit thành công
        foreach (var uri in storageUrisToDelete)
        {
            try
            {
                await objectStorage.DeleteAsync(uri, cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "Failed to delete storage object {Uri} for mission {MissionId} after DB commit.",
                    uri,
                    request.MissionId);
            }
        }

        return Result.Success(new DeleteMissionMediaResult(
            mission.Id,
            deletedMediaIds.Count,
            mission.Version));
    }

    private void AddAudit(
        DroneMission mission,
        List<Guid> deletedMediaIds,
        Guid actorId,
        DateTimeOffset changedAt)
    {
        using var newData = JsonSerializer.SerializeToDocument(new
        {
            MissionId = mission.Id,
            DeletedCount = deletedMediaIds.Count,
            DeletedMediaIds = deletedMediaIds
        });

        auditWriter.AddUserAction(
            sink: unitOfWork,
            tenantId: mission.TenantId,
            farmId: mission.FarmId,
            actorId: actorId,
            correlationId: executionContext.CorrelationId,
            entityType: nameof(DroneMission),
            entityId: mission.Id,
            action: "DELETE_MISSION_MEDIA",
            oldData: null,
            newData: newData,
            createdAt: changedAt);
    }
}
