using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Identity.Application.Abstractions.Persistence;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;

namespace AgriDrone.Modules.Identity.Application.Features.SystemManagers;

internal sealed class SuspendSystemManagerProfileCommandHandler(
    ISystemManagerProfileRepository repository,
    IIdentityUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IAuditLogSink auditLogSink,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    IActiveCaptureAssignmentGuard? activeCaptureGuard = null)
    : IRequestHandler<SuspendSystemManagerProfileCommand, Result<SystemManagerProfileResponse>>
{
    public async Task<Result<SystemManagerProfileResponse>> Handle(
        SuspendSystemManagerProfileCommand request,
        CancellationToken cancellationToken)
    {
        if (activeCaptureGuard is not null &&
            await activeCaptureGuard.HasInFlightCaptureForManagerAsync(
                request.ProfileId,
                cancellationToken))
        {
            return Result.Failure<SystemManagerProfileResponse>(
                AppError.Conflict(
                    "ACTIVE_CAPTURE_IN_FLIGHT",
                    "Cannot suspend system manager while an assigned drone capture is in flight."));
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
            "SUSPEND",
            (profile, now) => profile.Suspend(now, request.ExpectedVersion),
            cancellationToken);
    }
}
