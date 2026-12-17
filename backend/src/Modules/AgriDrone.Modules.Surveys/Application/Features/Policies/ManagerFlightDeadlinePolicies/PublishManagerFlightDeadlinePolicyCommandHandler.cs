using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.ManagerFlightDeadlinePolicies;

internal sealed class PublishManagerFlightDeadlinePolicyCommandHandler(
    IBusinessPolicyRepository policyRepository,
    ISurveysUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<
        PublishManagerFlightDeadlinePolicyCommand,
        Result<PublishManagerFlightDeadlinePolicyResponse>>
{
    public async Task<Result<PublishManagerFlightDeadlinePolicyResponse>> Handle(
        PublishManagerFlightDeadlinePolicyCommand request,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<PublishManagerFlightDeadlinePolicyResponse>(
                BusinessPolicyError.CurrentUserRequired());
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                async ct =>
                {
                    await unitOfWork.AcquireBusinessPolicyWriteLockAsync(ct);
                    return await PublishLockedAsync(request, actorId, ct);
                },
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<PublishManagerFlightDeadlinePolicyResponse>(
                BusinessPolicyError.ConcurrentUpdate());
        }
        catch (DbUpdateException ex)
        {
            return Result.Failure<PublishManagerFlightDeadlinePolicyResponse>(
                BusinessPolicyError.ConcurrentUpdate(ex.Message));
        }
    }

    private async Task<Result<PublishManagerFlightDeadlinePolicyResponse>> PublishLockedAsync(
        PublishManagerFlightDeadlinePolicyCommand request,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var latestPolicy = await policyRepository.GetLatestManagerFlightDeadlinePolicyAsync(
            cancellationToken);

        var currentLatestVersion = latestPolicy?.VersionNumber ?? 0;
        if (request.ExpectedLatestVersion.HasValue &&
            request.ExpectedLatestVersion.Value != currentLatestVersion)
        {
            return Result.Failure<PublishManagerFlightDeadlinePolicyResponse>(
                BusinessPolicyError.PredecessorMismatch(
                    request.ExpectedLatestVersion.Value,
                    currentLatestVersion));
        }

        var now = timeProvider.GetUtcNow();
        var nextVersionNumber = currentLatestVersion + 1;
        var predecessorId = latestPolicy?.Id;

        if (latestPolicy is not null && !latestPolicy.EffectiveTo.HasValue)
        {
            latestPolicy.Close(now);
        }

        ManagerFlightDeadlinePolicy newPolicy;
        try
        {
            newPolicy = ManagerFlightDeadlinePolicy.Create(
                id: Guid.NewGuid(),
                versionNumber: nextVersionNumber,
                predecessorVersionId: predecessorId,
                defaultDeadlineDays: request.DefaultDeadlineDays,
                minAllowedDeadlineDays: request.MinAllowedDeadlineDays,
                maxAllowedDeadlineDays: request.MaxAllowedDeadlineDays,
                allowPerOrderOverride: request.AllowPerOrderOverride,
                timeZoneId: request.TimeZoneId,
                effectiveFrom: now,
                effectiveTo: null,
                createdBy: actorId,
                createdAt: now,
                reasonCode: request.ReasonCode,
                evidenceReference: request.EvidenceReference);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<PublishManagerFlightDeadlinePolicyResponse>(
                BusinessPolicyError.InvalidLifecycle(ex.Message));
        }

        using var oldData = JsonSerializer.SerializeToDocument(new
        {
            PredecessorPolicyId = predecessorId,
            PredecessorVersion = currentLatestVersion
        });

        using var newData = JsonSerializer.SerializeToDocument(new
        {
            PolicyId = newPolicy.Id,
            newPolicy.VersionNumber,
            newPolicy.DefaultDeadlineDays,
            newPolicy.MinAllowedDeadlineDays,
            newPolicy.MaxAllowedDeadlineDays,
            newPolicy.AllowPerOrderOverride,
            newPolicy.TimeZoneId,
            newPolicy.EffectiveFrom,
            newPolicy.ReasonCode
        });

        policyRepository.AddManagerFlightDeadlinePolicy(newPolicy);

        auditWriter.AddSystemAdminAction(
            unitOfWork,
            actorId,
            executionContext.CorrelationId,
            "ManagerFlightDeadlinePolicy",
            newPolicy.Id,
            "PUBLISH_MANAGER_FLIGHT_DEADLINE_POLICY",
            oldData,
            newData,
            now);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(new PublishManagerFlightDeadlinePolicyResponse(
            newPolicy.Id,
            newPolicy.VersionNumber,
            newPolicy.PredecessorVersionId,
            newPolicy.DefaultDeadlineDays,
            newPolicy.MinAllowedDeadlineDays,
            newPolicy.MaxAllowedDeadlineDays,
            newPolicy.AllowPerOrderOverride,
            newPolicy.TimeZoneId,
            newPolicy.EffectiveFrom,
            newPolicy.EffectiveTo,
            newPolicy.ReasonCode,
            newPolicy.EvidenceReference));
    }
}
