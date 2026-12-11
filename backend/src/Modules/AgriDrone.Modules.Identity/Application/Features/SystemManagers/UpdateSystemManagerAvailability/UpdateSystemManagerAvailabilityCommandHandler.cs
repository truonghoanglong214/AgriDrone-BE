using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Identity.Application.Abstractions.Persistence;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;

namespace AgriDrone.Modules.Identity.Application.Features.SystemManagers;

internal sealed class UpdateSystemManagerAvailabilityCommandHandler(
    ISystemManagerProfileRepository repository,
    IIdentityUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IAuditLogSink auditLogSink,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    IActiveManagerAssignmentGuard? activeAssignmentGuard = null)
    : IRequestHandler<UpdateSystemManagerAvailabilityCommand, Result<SystemManagerProfileResponse>>
{
    public async Task<Result<SystemManagerProfileResponse>> Handle(
        UpdateSystemManagerAvailabilityCommand request,
        CancellationToken cancellationToken)
    {
        if (request.Availability == SystemManagerAvailabilityStatus.Busy)
        {
            return Result.Failure<SystemManagerProfileResponse>(
                AppError.Validation(
                    "SystemManager.ManualBusyNotAllowed",
                    "Trạng thái bận (BUSY) được hệ thống quản lý tự động theo đơn được giao, không thể đặt thủ công."));
        }

        if (request.Availability == SystemManagerAvailabilityStatus.Available &&
            activeAssignmentGuard is not null &&
            await activeAssignmentGuard.HasActiveUncheckedOutOrderAsync(
                request.ProfileId,
                cancellationToken))
        {
            return Result.Failure<SystemManagerProfileResponse>(
                AppError.Conflict(
                    "MANAGER_HAS_ACTIVE_UNCHECKED_OUT_ORDER",
                    "Manager đang có đơn được giao chưa checkout, không thể chuyển thủ công sang trạng thái rảnh (AVAILABLE)."));
        }

        return await SystemManagerProfileMutationExecutor.ExecuteAsync(
            repository,
            unitOfWork,
            auditWriter,
            auditLogSink,
            executionContext,
            timeProvider,
            request.ProfileId,
            request.Reason,
            request.ExpectedVersion,
            "UPDATE_AVAILABILITY",
            (profile, now) => profile.UpdateAvailability(
                request.Availability,
                now,
                request.ExpectedVersion),
            cancellationToken);
    }
}
