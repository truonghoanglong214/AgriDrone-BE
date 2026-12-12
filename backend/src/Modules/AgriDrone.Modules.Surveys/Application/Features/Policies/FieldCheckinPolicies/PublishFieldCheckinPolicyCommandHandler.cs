using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.FieldCheckinPolicies;

internal sealed class PublishFieldCheckinPolicyCommandHandler(
    IBusinessPolicyRepository policyRepository,
    ISurveysUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<
        PublishFieldCheckinPolicyCommand,
        Result<PublishFieldCheckinPolicyResponse>>
{
    public async Task<Result<PublishFieldCheckinPolicyResponse>> Handle(
        PublishFieldCheckinPolicyCommand request,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<PublishFieldCheckinPolicyResponse>(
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
            return Result.Failure<PublishFieldCheckinPolicyResponse>(
                BusinessPolicyError.ConcurrentUpdate());
        }
        catch (DbUpdateException ex)
        {
            return Result.Failure<PublishFieldCheckinPolicyResponse>(
                BusinessPolicyError.ConcurrentUpdate(ex.Message));
        }
    }

    private async Task<Result<PublishFieldCheckinPolicyResponse>> PublishLockedAsync(
        PublishFieldCheckinPolicyCommand request,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var latestPolicy = await policyRepository.GetLatestFieldCheckinPolicyAsync(
            cancellationToken);

        var currentLatestVersion = latestPolicy?.VersionNumber ?? 0;
        if (request.ExpectedLatestVersion.HasValue &&
            request.ExpectedLatestVersion.Value != currentLatestVersion)
        {
            return Result.Failure<PublishFieldCheckinPolicyResponse>(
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

        FieldCheckinPolicy newPolicy;
        try
        {
            newPolicy = FieldCheckinPolicy.Create(
                id: Guid.CreateVersion7(),
                versionNumber: nextVersionNumber,
                predecessorVersionId: predecessorId,
                requireForStartFlight: request.RequireForStartFlight,
                challengeTtlSeconds: request.ChallengeTtlSeconds,
                challengeReuseMinRemainingSeconds: request.ChallengeReuseMinRemainingSeconds,
                enforceCapturedAfterChallenge: request.EnforceCapturedAfterChallenge,
                maxCaptureAgeSeconds: request.MaxCaptureAgeSeconds,
                maxFutureSkewSeconds: request.MaxFutureSkewSeconds,
                maxGpsAccuracyMeters: request.MaxGpsAccuracyMeters,
                farmBufferMeters: request.FarmBufferMeters,
                outOfRangeMode: request.OutOfRangeMode,
                maxEvidencesPerStagePerAttempt: request.MaxEvidencesPerStagePerAttempt,
                maxFileSizeBytes: request.MaxFileSizeBytes,
                effectiveFrom: now,
                effectiveTo: null,
                createdBy: actorId,
                createdAt: now,
                reasonCode: request.ReasonCode,
                evidenceReference: request.EvidenceReference);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<PublishFieldCheckinPolicyResponse>(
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
            newPolicy.RequireForStartFlight,
            newPolicy.ChallengeTtlSeconds,
            newPolicy.ChallengeReuseMinRemainingSeconds,
            newPolicy.EnforceCapturedAfterChallenge,
            newPolicy.MaxCaptureAgeSeconds,
            newPolicy.MaxFutureSkewSeconds,
            newPolicy.MaxGpsAccuracyMeters,
            newPolicy.FarmBufferMeters,
            OutOfRangeMode = newPolicy.OutOfRangeMode.ToString(),
            newPolicy.MaxEvidencesPerStagePerAttempt,
            newPolicy.MaxFileSizeBytes,
            newPolicy.EffectiveFrom,
            newPolicy.ReasonCode
        });

        policyRepository.AddFieldCheckinPolicy(newPolicy);

        auditWriter.AddSystemAdminAction(
            unitOfWork,
            actorId,
            executionContext.CorrelationId,
            "FieldCheckinPolicy",
            newPolicy.Id,
            "PUBLISH_FIELD_CHECKIN_POLICY",
            oldData,
            newData,
            now);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(new PublishFieldCheckinPolicyResponse(
            newPolicy.Id,
            newPolicy.VersionNumber,
            newPolicy.PredecessorVersionId,
            newPolicy.RequireForStartFlight,
            newPolicy.ChallengeTtlSeconds,
            newPolicy.ChallengeReuseMinRemainingSeconds,
            newPolicy.EnforceCapturedAfterChallenge,
            newPolicy.MaxCaptureAgeSeconds,
            newPolicy.MaxFutureSkewSeconds,
            newPolicy.MaxGpsAccuracyMeters,
            newPolicy.FarmBufferMeters,
            newPolicy.OutOfRangeMode,
            newPolicy.MaxEvidencesPerStagePerAttempt,
            newPolicy.MaxFileSizeBytes,
            newPolicy.EffectiveFrom,
            newPolicy.EffectiveTo,
            newPolicy.ReasonCode,
            newPolicy.EvidenceReference));
    }
}
