using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Database.Surveys;

internal sealed class CaptureFieldCheckinCoordinator(
    AgriDroneSchemaDbContext db,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    ICaptureFieldEvidenceStorage evidenceStorage)
    : ICaptureFieldCheckinCoordinator
{
    public async Task<Result<FieldCheckinChallengeView>> IssueChallengeAsync(
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<FieldCheckinChallengeView>(Forbidden());
        }

        if (orderId == Guid.Empty || attemptId == Guid.Empty)
        {
            return Result.Failure<FieldCheckinChallengeView>(
                NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát hoặc lần bay tương ứng."));
        }

        var orderScope = await db.Set<SurveyOrder>()
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.TenantId, o.FarmId })
            .SingleOrDefaultAsync(cancellationToken);
        if (orderScope is null)
        {
            return Result.Failure<FieldCheckinChallengeView>(
                NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát."));
        }

        return await ExecuteInTransactionAsync<FieldCheckinChallengeView>(
            async token =>
            {
                // ADR 0020 Rank 0: Lock active FieldCheckinPolicy FOR SHARE
                var policy = await LockActivePolicyAsync(token);
                if (policy is null)
                {
                    return Result.Failure<FieldCheckinChallengeView>(
                        FieldCheckinErrors.PolicyNotConfigured());
                }

                // ADR 0020 Rank 1: Lock Manager profile & farm assignment FOR SHARE
                var profileId = await LockActiveManagerProfileIdAsync(actorId, token);
                if (profileId is null)
                {
                    return Result.Failure<FieldCheckinChallengeView>(Forbidden());
                }

                var hasFarmAssignment = await HasLockedFarmManagerAssignmentAsync(
                    orderScope.TenantId,
                    orderScope.FarmId,
                    profileId.Value,
                    token);

                // ADR 0020 Rank 2: Lock Order & Attempt FOR SHARE
                var order = await LockOrderForShareAsync(orderId, token);
                var attempt = await LockAttemptForShareAsync(orderId, attemptId, token);
                if (order is null || attempt is null)
                {
                    return Result.Failure<FieldCheckinChallengeView>(
                        NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát hoặc lần bay tương ứng."));
                }

                if (!await IsAuthorizedManagerForOrderAsync(order, profileId.Value, hasFarmAssignment, token))
                {
                    return Result.Failure<FieldCheckinChallengeView>(Forbidden());
                }

                if (order.Scope != ContractScope.V3 ||
                    order.Status != SurveyOrderStatus.ReadyForCapture ||
                    attempt.Status is not (CaptureAttemptStatus.Planned or CaptureAttemptStatus.PreflightReady))
                {
                    return Result.Failure<FieldCheckinChallengeView>(
                        Conflict("CAPTURE_VERSION_CONFLICT", "Trạng thái đơn hoặc lần bay chưa sẵn sàng để check-in hiện trường."));
                }

                var now = timeProvider.GetUtcNow();
                if (!await IsCaptureGateOpenAsync(order, attempt, now, token))
                {
                    return Result.Failure<FieldCheckinChallengeView>(
                        FieldCheckinErrors.CaptureGateClosed());
                }

                var farmRefResult = await ResolveFarmDistanceReferenceAsync(
                    order.FarmId,
                    order.TenantId,
                    policy,
                    token);
                if (farmRefResult.IsFailure)
                {
                    return Result.Failure<FieldCheckinChallengeView>(farmRefResult.Error);
                }

                var existingEvidenceCount = await db.Set<CaptureFieldEvidence>()
                    .AsNoTracking()
                    .CountAsync(
                        e => e.CaptureAttemptId == attempt.Id &&
                             e.Stage == CaptureFieldEvidenceStage.PreFlightCheckin,
                        token);

                var existingChallenge = await db.Set<CaptureFieldCheckinChallenge>()
                    .Where(c => c.CaptureAttemptId == attempt.Id &&
                                c.SystemManagerProfileId == profileId.Value &&
                                c.PolicyVersionId == policy.Id &&
                                c.ConsumedAt == null)
                    .OrderByDescending(c => c.ExpiresAt)
                    .FirstOrDefaultAsync(token);

                if (existingChallenge is not null &&
                    existingChallenge.CanReuse(now, policy.ChallengeReuseMinRemainingSeconds))
                {
                    return Result.Success(ToChallengeView(
                        existingChallenge,
                        policy,
                        farmRefResult.Value.AllowedRadiusMeters,
                        farmRefResult.Value.DistanceReferenceSource,
                        existingEvidenceCount,
                        reused: true));
                }

                var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                var expiresAt = now.AddSeconds(policy.ChallengeTtlSeconds);
                var challenge = CaptureFieldCheckinChallenge.Create(
                    Guid.CreateVersion7(),
                    policy.Id,
                    order.Id,
                    attempt.Id,
                    profileId.Value,
                    nonce,
                    now,
                    expiresAt);

                db.Set<CaptureFieldCheckinChallenge>().Add(challenge);
                await db.SaveChangesAsync(token);

                return Result.Success(ToChallengeView(
                    challenge,
                    policy,
                    farmRefResult.Value.AllowedRadiusMeters,
                    farmRefResult.Value.DistanceReferenceSource,
                    existingEvidenceCount,
                    reused: false));
            },
            cancellationToken);
    }

    public async Task<Result<CaptureFieldEvidenceView>> SubmitFieldCheckinAsync(
        SubmitFieldCheckinInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<CaptureFieldEvidenceView>(Forbidden());
        }

        var validationResult = ValidatePreliminaryInput(input);
        if (validationResult.IsFailure)
        {
            return Result.Failure<CaptureFieldEvidenceView>(validationResult.Error);
        }

        var validated = validationResult.Value;

        // Pre-check OUTSIDE transaction before uploading image bytes to MinIO
        var prePolicy = await db.Set<FieldCheckinPolicy>()
            .AsNoTracking()
            .Where(p => p.EffectiveTo == null)
            .OrderByDescending(p => p.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);
        if (prePolicy is null)
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                FieldCheckinErrors.PolicyNotConfigured());
        }

        var preProfileId = await FindActiveManagerProfileIdAsync(actorId, cancellationToken);
        if (preProfileId is null)
        {
            return Result.Failure<CaptureFieldEvidenceView>(Forbidden());
        }

        var preOrder = await db.Set<SurveyOrder>()
            .AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == input.OrderId, cancellationToken);
        var preAttempt = preOrder is null
            ? null
            : await db.Set<CaptureAttempt>()
                .AsNoTracking()
                .SingleOrDefaultAsync(a => a.Id == input.AttemptId && a.OrderId == input.OrderId, cancellationToken);
        if (preOrder is null || preAttempt is null)
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát hoặc lần bay tương ứng."));
        }

        var preHasFarmAssignment = await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.farm_manager_assignments a
            WHERE a.tenant_id = {preOrder.TenantId}
              AND a.farm_id = {preOrder.FarmId}
              AND a.system_manager_profile_id = {preProfileId.Value}
              AND a.ended_at IS NULL
            LIMIT 1
            """).AnyAsync(cancellationToken);

        if (!await IsAuthorizedManagerForOrderAsync(preOrder, preProfileId.Value, preHasFarmAssignment, cancellationToken))
        {
            return Result.Failure<CaptureFieldEvidenceView>(Forbidden());
        }

        var preReplay = await db.Set<CaptureFieldEvidence>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                e => e.CaptureAttemptId == input.AttemptId && e.OperationId == input.OperationId,
                cancellationToken);
        if (preReplay is not null)
        {
            return CheckReplayCompatibility(preReplay, validated.Sha256, validated.Stage);
        }

        if (preOrder.Scope != ContractScope.V3 ||
            preOrder.Status != SurveyOrderStatus.ReadyForCapture ||
            preAttempt.Status is not (CaptureAttemptStatus.Planned or CaptureAttemptStatus.PreflightReady))
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                Conflict("CAPTURE_VERSION_CONFLICT", "Trạng thái đơn hoặc lần bay chưa sẵn sàng để check-in hiện trường."));
        }

        var preNow = timeProvider.GetUtcNow();
        if (!await IsCaptureGateOpenAsync(preOrder, preAttempt, preNow, cancellationToken))
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                FieldCheckinErrors.CaptureGateClosed());
        }

        var preEvidenceCount = await db.Set<CaptureFieldEvidence>()
            .AsNoTracking()
            .CountAsync(
                e => e.CaptureAttemptId == preAttempt.Id &&
                     e.Stage == validated.Stage,
                cancellationToken);
        if (preEvidenceCount >= prePolicy.MaxEvidencesPerStagePerAttempt)
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                FieldCheckinErrors.LimitReached(prePolicy.MaxEvidencesPerStagePerAttempt));
        }

        var preChallenge = await db.Set<CaptureFieldCheckinChallenge>()
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Nonce == validated.Nonce, cancellationToken);
        if (preChallenge is null ||
            !preChallenge.IsValidFor(preOrder.Id, preAttempt.Id, preProfileId.Value, preNow))
        {
            return Result.Failure<CaptureFieldEvidenceView>(
                FieldCheckinErrors.ChallengeInvalid());
        }

        var prePolicyChecks = await EvaluatePolicyRulesAsync(
            preOrder,
            prePolicy,
            preChallenge,
            validated,
            input,
            preNow,
            cancellationToken);
        if (prePolicyChecks.IsFailure)
        {
            return Result.Failure<CaptureFieldEvidenceView>(prePolicyChecks.Error);
        }

        // Upload image to MinIO (verifies magic bytes, policy file size limit, and SHA-256)
        var uploadResult = await evidenceStorage.UploadAsync(
            preOrder.TenantId,
            input.OrderId,
            input.AttemptId,
            input.FileStream,
            validated.Sha256,
            prePolicy.MaxFileSizeBytes,
            cancellationToken);
        if (uploadResult.IsFailure)
        {
            return Result.Failure<CaptureFieldEvidenceView>(uploadResult.Error);
        }

        var uploaded = uploadResult.Value;
        var shouldCleanupUploadedFile = true;

        try
        {
            var txResult = await ExecuteInTransactionAsync<CaptureFieldEvidenceView>(
                async token =>
                {
                    // ADR 0020 Rank 0: Lock active policy FOR SHARE
                    var lockedPolicy = await LockActivePolicyAsync(token);
                    if (lockedPolicy is null)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            FieldCheckinErrors.PolicyNotConfigured());
                    }

                    // ADR 0020 Rank 1: Lock manager profile + farm assignment FOR SHARE
                    var profileId = await LockActiveManagerProfileIdAsync(actorId, token);
                    if (profileId is null)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(Forbidden());
                    }

                    var hasFarmAssignment = await HasLockedFarmManagerAssignmentAsync(
                        preOrder.TenantId,
                        preOrder.FarmId,
                        profileId.Value,
                        token);

                    // ADR 0020 Rank 2: Lock Order FOR UPDATE -> Attempt FOR SHARE -> Challenge FOR UPDATE
                    var order = await LockOrderForUpdateAsync(input.OrderId, token);
                    var attempt = await LockAttemptForShareAsync(input.OrderId, input.AttemptId, token);
                    if (order is null || attempt is null)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát hoặc lần bay tương ứng."));
                    }

                    if (!await IsAuthorizedManagerForOrderAsync(order, profileId.Value, hasFarmAssignment, token))
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(Forbidden());
                    }

                    var replayInsideTx = await db.Set<CaptureFieldEvidence>()
                        .AsNoTracking()
                        .SingleOrDefaultAsync(
                            e => e.CaptureAttemptId == input.AttemptId && e.OperationId == input.OperationId,
                            token);
                    if (replayInsideTx is not null)
                    {
                        return CheckReplayCompatibility(replayInsideTx, validated.Sha256, validated.Stage);
                    }

                    if (order.Scope != ContractScope.V3 ||
                        order.Status != SurveyOrderStatus.ReadyForCapture ||
                        attempt.Status is not (CaptureAttemptStatus.Planned or CaptureAttemptStatus.PreflightReady))
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            Conflict("CAPTURE_VERSION_CONFLICT", "Trạng thái đơn hoặc lần bay chưa sẵn sàng để check-in hiện trường."));
                    }

                    var txNow = timeProvider.GetUtcNow();
                    if (!await IsCaptureGateOpenAsync(order, attempt, txNow, token))
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            FieldCheckinErrors.CaptureGateClosed());
                    }

                    var currentCount = await db.Set<CaptureFieldEvidence>()
                        .CountAsync(
                            e => e.CaptureAttemptId == attempt.Id && e.Stage == validated.Stage,
                            token);
                    if (currentCount >= lockedPolicy.MaxEvidencesPerStagePerAttempt)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            FieldCheckinErrors.LimitReached(lockedPolicy.MaxEvidencesPerStagePerAttempt));
                    }

                    var challenge = await LockChallengeByNonceAsync(validated.Nonce, token);
                    if (challenge is null ||
                        !challenge.IsValidFor(order.Id, attempt.Id, profileId.Value, txNow))
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            FieldCheckinErrors.ChallengeInvalid());
                    }

                    if (uploaded.FileSizeBytes > lockedPolicy.MaxFileSizeBytes)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(
                            FieldCheckinErrors.ImageInvalid(
                                $"Dung lượng ảnh vượt quá giới hạn {lockedPolicy.MaxFileSizeBytes} bytes theo chính sách hiện hành."));
                    }

                    var evaluationResult = await EvaluatePolicyRulesAsync(
                        order,
                        lockedPolicy,
                        challenge,
                        validated,
                        input,
                        txNow,
                        token);
                    if (evaluationResult.IsFailure)
                    {
                        return Result.Failure<CaptureFieldEvidenceView>(evaluationResult.Error);
                    }

                    var evaluation = evaluationResult.Value;
                    var evidence = CaptureFieldEvidence.Create(
                        Guid.CreateVersion7(),
                        lockedPolicy.Id,
                        order.Id,
                        attempt.Id,
                        order.TenantId,
                        order.FarmId,
                        profileId.Value,
                        validated.Stage,
                        challenge.Id,
                        uploaded.ObjectKey,
                        uploaded.ContentType,
                        uploaded.FileSizeBytes,
                        uploaded.Sha256,
                        input.Latitude,
                        input.Longitude,
                        input.HorizontalAccuracyMeters,
                        evaluation.DistanceToFarmMeters,
                        evaluation.AllowedRadiusMeters,
                        evaluation.DistanceReferenceSource,
                        input.IsMockLocationDetected,
                        validated.DeviceCapturedAtUtc,
                        exifCapturedAt: null,
                        serverReceivedAt: txNow,
                        validated.ClientPlatform,
                        validated.DeviceModel,
                        validated.Note,
                        evaluation.VerificationStatus,
                        evaluation.VerificationNote,
                        input.OperationId,
                        actorId,
                        txNow);

                    challenge.Consume(evidence.Id, txNow);
                    db.Set<CaptureFieldEvidence>().Add(evidence);

                    using var newData = JsonSerializer.SerializeToDocument(new
                    {
                        EvidenceId = evidence.Id,
                        evidence.PolicyVersionId,
                        evidence.SurveyOrderId,
                        evidence.CaptureAttemptId,
                        Stage = evidence.Stage.ToString(),
                        VerificationStatus = evidence.VerificationStatus.ToString(),
                        evidence.DistanceToFarmMeters,
                        evidence.AllowedRadiusMeters,
                        evidence.DistanceReferenceSource,
                        evidence.Sha256,
                        evidence.MinioObjectKey
                    });

                    db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                        order.TenantId,
                        order.FarmId,
                        actorId,
                        ResolveCorrelationId(),
                        nameof(CaptureFieldEvidence),
                        evidence.Id,
                        "CAPTURE_FIELD_CHECKIN_RECORDED",
                        null,
                        newData,
                        txNow));

                    await db.SaveChangesAsync(token);

                    if (evidence.VerificationStatus == CaptureFieldEvidenceVerificationStatus.FlaggedOutOfRange)
                    {
                        var noticeBody = string.Create(
                            CultureInfo.InvariantCulture,
                            $"Đơn {order.OrderNumber}: vị trí check-in cách nông trại {evidence.DistanceToFarmMeters:F1} m (cho phép {evidence.AllowedRadiusMeters:F1} m).");
                        await PublishOrderNoticeAsync(
                            order.Id,
                            "CAPTURE_FIELD_CHECKIN_FLAGGED",
                            evidence.Id.ToString("D"),
                            "ADMIN",
                            "Cảnh báo check-in ngoài phạm vi nông trại",
                            noticeBody,
                            txNow,
                            token);
                    }

                    await SignalOrderChangedAsync(order.Id, token);

                    return Result.Success(ToEvidenceView(evidence, isReplay: false));
                },
                cancellationToken);

            // Keep newly uploaded file ONLY when a new evidence record was persisted (not failed, not replay)
            if (txResult.IsSuccess && !txResult.Value.IsReplay)
            {
                shouldCleanupUploadedFile = false;
            }

            return txResult;
        }
        finally
        {
            if (shouldCleanupUploadedFile)
            {
                await evidenceStorage.DeleteBestEffortAsync(uploaded.ObjectKey, CancellationToken.None);
            }
        }
    }

    public async Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetAttemptEvidencesAsync(
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<IReadOnlyList<CaptureFieldEvidenceView>>(Forbidden());
        }

        if (!await CanReadOrderEvidencesAsync(orderId, actorId, cancellationToken))
        {
            var orderExists = await db.Set<SurveyOrder>()
                .AsNoTracking()
                .AnyAsync(o => o.Id == orderId && o.Scope == ContractScope.V3, cancellationToken);
            return Result.Failure<IReadOnlyList<CaptureFieldEvidenceView>>(
                orderExists
                    ? Forbidden()
                    : NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát."));
        }

        var attemptExists = await db.Set<CaptureAttempt>()
            .AsNoTracking()
            .AnyAsync(a => a.Id == attemptId && a.OrderId == orderId, cancellationToken);
        if (!attemptExists)
        {
            return Result.Failure<IReadOnlyList<CaptureFieldEvidenceView>>(
                NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy lần bay thuộc đơn khảo sát."));
        }

        var items = await db.Set<CaptureFieldEvidence>()
            .AsNoTracking()
            .Where(e => e.SurveyOrderId == orderId && e.CaptureAttemptId == attemptId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<CaptureFieldEvidenceView>>(
            items.Select(e => ToEvidenceView(e, isReplay: false)).ToArray());
    }

    public async Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetOrderEvidencesAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<IReadOnlyList<CaptureFieldEvidenceView>>(Forbidden());
        }

        if (!await CanReadOrderEvidencesAsync(orderId, actorId, cancellationToken))
        {
            var orderExists = await db.Set<SurveyOrder>()
                .AsNoTracking()
                .AnyAsync(o => o.Id == orderId && o.Scope == ContractScope.V3, cancellationToken);
            return Result.Failure<IReadOnlyList<CaptureFieldEvidenceView>>(
                orderExists
                    ? Forbidden()
                    : NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát."));
        }

        var items = await db.Set<CaptureFieldEvidence>()
            .AsNoTracking()
            .Where(e => e.SurveyOrderId == orderId)
            .OrderByDescending(e => e.CreatedAt)
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<CaptureFieldEvidenceView>>(
            items.Select(e => ToEvidenceView(e, isReplay: false)).ToArray());
    }

    public async Task<Result<Uri>> GetEvidenceDownloadUriAsync(
        Guid orderId,
        Guid? attemptId,
        Guid evidenceId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<Uri>(Forbidden());
        }

        if (!await CanReadOrderEvidencesAsync(orderId, actorId, cancellationToken))
        {
            var orderExists = await db.Set<SurveyOrder>()
                .AsNoTracking()
                .AnyAsync(o => o.Id == orderId && o.Scope == ContractScope.V3, cancellationToken);
            return Result.Failure<Uri>(
                orderExists
                    ? Forbidden()
                    : NotFound("CAPTURE_GRAPH_NOT_FOUND", "Không tìm thấy đơn khảo sát."));
        }

        var evidence = await db.Set<CaptureFieldEvidence>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                e => e.Id == evidenceId &&
                     e.SurveyOrderId == orderId &&
                     (!attemptId.HasValue || e.CaptureAttemptId == attemptId.Value),
                cancellationToken);
        if (evidence is null)
        {
            return Result.Failure<Uri>(
                NotFound("FIELD_EVIDENCE_NOT_FOUND", "Không tìm thấy bằng chứng check-in hiện trường."));
        }

        if (!await evidenceStorage.ExistsAsync(
                evidence.TenantId,
                evidence.SurveyOrderId,
                evidence.CaptureAttemptId,
                evidence.MinioObjectKey,
                CaptureFieldEvidence.PhysicalMaxFileSizeBytes,
                cancellationToken))
        {
            return Result.Failure<Uri>(
                NotFound("FIELD_EVIDENCE_OBJECT_NOT_FOUND", "Tệp ảnh bằng chứng không còn tồn tại trên kho lưu trữ."));
        }

        var uri = await evidenceStorage.GetDownloadUriAsync(evidence.MinioObjectKey, cancellationToken);
        return Result.Success(uri);
    }

    private async Task<Result<PolicyEvaluation>> EvaluatePolicyRulesAsync(
        SurveyOrder order,
        FieldCheckinPolicy policy,
        CaptureFieldCheckinChallenge challenge,
        ValidatedInput validated,
        SubmitFieldCheckinInput input,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (policy.IsTimeSkewInvalid(validated.DeviceCapturedAtUtc, nowUtc))
        {
            return Result.Failure<PolicyEvaluation>(FieldCheckinErrors.TimeSkew());
        }

        if (policy.IsCapturedBeforeChallenge(validated.DeviceCapturedAtUtc, challenge.IssuedAt))
        {
            return Result.Failure<PolicyEvaluation>(FieldCheckinErrors.CapturedBeforeChallenge());
        }

        if (input.IsMockLocationDetected)
        {
            return Result.Failure<PolicyEvaluation>(FieldCheckinErrors.MockLocationRejected());
        }

        if (input.HorizontalAccuracyMeters > policy.MaxGpsAccuracyMeters)
        {
            return Result.Failure<PolicyEvaluation>(
                FieldCheckinErrors.GpsAccuracyTooLow(
                    input.HorizontalAccuracyMeters,
                    policy.MaxGpsAccuracyMeters));
        }

        var distanceResult = await ComputeDistanceToFarmAsync(
            order.FarmId,
            order.TenantId,
            input.Latitude,
            input.Longitude,
            policy,
            cancellationToken);
        if (distanceResult.IsFailure)
        {
            return Result.Failure<PolicyEvaluation>(distanceResult.Error);
        }

        var distance = distanceResult.Value;
        if (distance.DistanceToFarmMeters > distance.AllowedRadiusMeters)
        {
            if (policy.OutOfRangeMode == FieldCheckinOutOfRangeMode.StrictReject)
            {
                return Result.Failure<PolicyEvaluation>(
                    FieldCheckinErrors.OutOfRange(
                        distance.DistanceToFarmMeters,
                        distance.AllowedRadiusMeters));
            }

            return Result.Success(new PolicyEvaluation(
                distance.DistanceToFarmMeters,
                distance.AllowedRadiusMeters,
                distance.DistanceReferenceSource,
                CaptureFieldEvidenceVerificationStatus.FlaggedOutOfRange,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Vị trí chụp cách nông trại {distance.DistanceToFarmMeters:F1} m (vượt bán kính cho phép {distance.AllowedRadiusMeters:F1} m).")));
        }

        return Result.Success(new PolicyEvaluation(
            distance.DistanceToFarmMeters,
            distance.AllowedRadiusMeters,
            distance.DistanceReferenceSource,
            CaptureFieldEvidenceVerificationStatus.Verified,
            null));
    }

    private async Task<Result<FarmDistanceReference>> ResolveFarmDistanceReferenceAsync(
        Guid farmId,
        Guid tenantId,
        FieldCheckinPolicy policy,
        CancellationToken cancellationToken)
    {
        var row = await db.Database.SqlQuery<FarmReferenceRow>($"""
            SELECT
                CASE
                    WHEN ab.id IS NOT NULL THEN 'APPROVED_BOUNDARY'
                    WHEN f.boundary IS NOT NULL THEN 'FARM_POLYGON'
                    WHEN f.center_point IS NOT NULL THEN 'FARM_CENTER_AREA'
                    ELSE NULL
                END AS "Source",
                f.area_hectares AS "AreaHectares"
            FROM farm.farms f
            LEFT JOIN LATERAL (
                SELECT b.id
                FROM farm.farm_boundaries b
                WHERE b.farm_id = f.id
                  AND b.tenant_id = f.tenant_id
                  AND b.status = 'APPROVED'::system.farm_boundary_status
                ORDER BY b.version_number DESC
                LIMIT 1
            ) ab ON TRUE
            WHERE f.id = {farmId} AND f.tenant_id = {tenantId}
            """)
            .SingleOrDefaultAsync(cancellationToken);

        if (row?.Source is null)
        {
            return Result.Failure<FarmDistanceReference>(
                FieldCheckinErrors.FarmLocationNotConfigured());
        }

        var allowedRadius = ComputeAllowedRadiusMeters(row.Source, row.AreaHectares, policy.FarmBufferMeters);
        return Result.Success(new FarmDistanceReference(row.Source, allowedRadius));
    }

    private async Task<Result<FarmDistanceCalculation>> ComputeDistanceToFarmAsync(
        Guid farmId,
        Guid tenantId,
        double latitude,
        double longitude,
        FieldCheckinPolicy policy,
        CancellationToken cancellationToken)
    {
        var row = await db.Database.SqlQuery<FarmDistanceRow>($"""
            SELECT
                CASE
                    WHEN ab.id IS NOT NULL THEN 'APPROVED_BOUNDARY'
                    WHEN f.boundary IS NOT NULL THEN 'FARM_POLYGON'
                    WHEN f.center_point IS NOT NULL THEN 'FARM_CENTER_AREA'
                    ELSE NULL
                END AS "Source",
                f.area_hectares AS "AreaHectares",
                CASE
                    WHEN ab.id IS NOT NULL THEN ST_Distance(ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)::geography, ab.geometry::geography)
                    WHEN f.boundary IS NOT NULL THEN ST_Distance(ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)::geography, f.boundary::geography)
                    WHEN f.center_point IS NOT NULL THEN ST_Distance(ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)::geography, f.center_point::geography)
                    ELSE NULL
                END AS "DistanceMeters"
            FROM farm.farms f
            LEFT JOIN LATERAL (
                SELECT b.id, b.geometry
                FROM farm.farm_boundaries b
                WHERE b.farm_id = f.id
                  AND b.tenant_id = f.tenant_id
                  AND b.status = 'APPROVED'::system.farm_boundary_status
                ORDER BY b.version_number DESC
                LIMIT 1
            ) ab ON TRUE
            WHERE f.id = {farmId} AND f.tenant_id = {tenantId}
            """)
            .SingleOrDefaultAsync(cancellationToken);

        if (row?.Source is null || !row.DistanceMeters.HasValue)
        {
            return Result.Failure<FarmDistanceCalculation>(
                FieldCheckinErrors.FarmLocationNotConfigured());
        }

        var allowedRadius = ComputeAllowedRadiusMeters(row.Source, row.AreaHectares, policy.FarmBufferMeters);
        return Result.Success(new FarmDistanceCalculation(
            row.Source,
            allowedRadius,
            Math.Max(0.0, row.DistanceMeters.Value)));
    }

    private static double ComputeAllowedRadiusMeters(
        string source,
        decimal? areaHectares,
        double farmBufferMeters)
    {
        if (!string.Equals(source, "FARM_CENTER_AREA", StringComparison.Ordinal))
        {
            return farmBufferMeters;
        }

        var hectares = areaHectares.HasValue ? (double)areaHectares.Value : 0.0;
        var farmEquivalentRadius = hectares > 0.0
            ? Math.Sqrt(hectares * 10_000.0 / Math.PI)
            : 0.0;
        return Math.Max(farmBufferMeters, farmEquivalentRadius + farmBufferMeters);
    }

    private async Task<bool> IsAuthorizedManagerForOrderAsync(
        SurveyOrder order,
        Guid managerProfileId,
        bool hasFarmAssignment,
        CancellationToken cancellationToken)
    {
        var activeOrderAssignment = await db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .Where(a => a.SurveyOrderId == order.Id &&
                        (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                         a.Status == SurveyOrderManagerAssignmentStatus.Accepted))
            .Select(a => new { a.SystemManagerProfileId, a.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (activeOrderAssignment is not null)
        {
            return activeOrderAssignment.SystemManagerProfileId == managerProfileId &&
                   activeOrderAssignment.Status == SurveyOrderManagerAssignmentStatus.Accepted;
        }

        if (order.AssignedSystemManagerProfileId.HasValue)
        {
            return order.AssignedSystemManagerProfileId.Value == managerProfileId;
        }

        return hasFarmAssignment;
    }

    private async Task<bool> CanReadOrderEvidencesAsync(
        Guid orderId,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var order = await db.Set<SurveyOrder>()
            .AsNoTracking()
            .Where(o => o.Id == orderId && o.Scope == ContractScope.V3)
            .Select(o => new { o.Id, o.TenantId, o.FarmId, o.AssignedSystemManagerProfileId })
            .SingleOrDefaultAsync(cancellationToken);
        if (order is null)
        {
            return false;
        }

        if (await IsActiveAdminAsync(actorId, cancellationToken))
        {
            return true;
        }

        var profileId = await FindActiveManagerProfileIdAsync(actorId, cancellationToken);
        if (profileId is null)
        {
            return false;
        }

        if (order.AssignedSystemManagerProfileId == profileId.Value)
        {
            return true;
        }

        var hasOrderAssignmentHistory = await db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .AnyAsync(
                a => a.SurveyOrderId == order.Id && a.SystemManagerProfileId == profileId.Value,
                cancellationToken);
        if (hasOrderAssignmentHistory)
        {
            return true;
        }

        if (order.AssignedSystemManagerProfileId.HasValue)
        {
            return false;
        }

        return await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.farm_manager_assignments a
            WHERE a.tenant_id = {order.TenantId}
              AND a.farm_id = {order.FarmId}
              AND a.system_manager_profile_id = {profileId.Value}
              AND a.ended_at IS NULL
            LIMIT 1
            """).AnyAsync(cancellationToken);
    }

    private async Task<bool> IsCaptureGateOpenAsync(
        SurveyOrder order,
        CaptureAttempt attempt,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var appointmentPurpose = attempt.MappingSourceAttemptId.HasValue
            ? SurveyAppointmentPurpose.DiseaseCapture
            : SurveyAppointmentPurpose.Capture;

        var appointment = await db.Set<SurveyAppointment>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.SurveyOrderId == order.Id &&
                     a.Purpose == appointmentPurpose &&
                     a.Status == SurveyAppointmentStatus.Confirmed,
                cancellationToken);

        var obligation = order.DepositObligationId.HasValue
            ? await db.Set<SurveyDepositObligation>()
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    d => d.Id == order.DepositObligationId.Value && d.SurveyOrderId == order.Id,
                    cancellationToken)
            : null;

        return appointment is not null &&
               nowUtc >= appointment.ProposedStartAt &&
               nowUtc < appointment.ProposedEndAt &&
               obligation?.IsSatisfied == true;
    }

    private Task<FieldCheckinPolicy?> LockActivePolicyAsync(CancellationToken cancellationToken) =>
        db.Set<FieldCheckinPolicy>()
            .FromSqlInterpolated($"""
                SELECT p.* FROM survey.field_checkin_policies p
                WHERE p.effective_to IS NULL
                ORDER BY p.version_number DESC
                LIMIT 1
                FOR SHARE OF p
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<Guid?> LockActiveManagerProfileIdAsync(Guid actorId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT p.id AS "Value"
            FROM identity.system_manager_profiles p
            JOIN identity.users u ON u.id = p.user_id
            WHERE p.user_id = {actorId}
              AND p.status = 'ACTIVE'::system.system_manager_profile_status
              AND u.status = 'ACTIVE'::system.user_status
              AND u.deleted_at IS NULL
            LIMIT 1
            FOR SHARE OF p, u
            """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<bool> HasLockedFarmManagerAssignmentAsync(
        Guid tenantId,
        Guid farmId,
        Guid managerProfileId,
        CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.farm_manager_assignments a
            WHERE a.tenant_id = {tenantId}
              AND a.farm_id = {farmId}
              AND a.system_manager_profile_id = {managerProfileId}
              AND a.ended_at IS NULL
            LIMIT 1
            FOR SHARE OF a
            """)
            .AnyAsync(cancellationToken);

    private Task<SurveyOrder?> LockOrderForShareAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>()
            .FromSqlInterpolated($"""
                SELECT o.*, o.xmin FROM survey.survey_orders o
                WHERE o.id = {orderId}
                FOR SHARE OF o
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<SurveyOrder?> LockOrderForUpdateAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>()
            .FromSqlInterpolated($"""
                SELECT o.*, o.xmin FROM survey.survey_orders o
                WHERE o.id = {orderId}
                FOR UPDATE OF o
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<CaptureAttempt?> LockAttemptForShareAsync(
        Guid orderId,
        Guid attemptId,
        CancellationToken cancellationToken) =>
        db.Set<CaptureAttempt>()
            .FromSqlInterpolated($"""
                SELECT a.* FROM survey.capture_attempts a
                WHERE a.id = {attemptId} AND a.order_id = {orderId}
                FOR SHARE OF a
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<CaptureFieldCheckinChallenge?> LockChallengeByNonceAsync(
        string nonce,
        CancellationToken cancellationToken) =>
        db.Set<CaptureFieldCheckinChallenge>()
            .FromSqlInterpolated($"""
                SELECT c.* FROM survey.capture_field_checkin_challenges c
                WHERE c.nonce = {nonce}
                FOR UPDATE OF c
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<Guid?> FindActiveManagerProfileIdAsync(Guid actorId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT p.id AS "Value"
            FROM identity.system_manager_profiles p
            JOIN identity.users u ON u.id = p.user_id
            WHERE p.user_id = {actorId}
              AND p.status = 'ACTIVE'::system.system_manager_profile_status
              AND u.status = 'ACTIVE'::system.user_status
              AND u.deleted_at IS NULL
            LIMIT 1
            """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<bool> IsActiveAdminAsync(Guid actorId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.users u
            JOIN identity.user_roles ur ON ur.user_id = u.id
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE u.id = {actorId}
              AND u.status = 'ACTIVE'::system.user_status
              AND u.deleted_at IS NULL
              AND r.code = 'SYSTEM_ADMIN'
            LIMIT 1
            """)
            .AnyAsync(cancellationToken);

    private Task<int> PublishOrderNoticeAsync(
        Guid orderId,
        string kind,
        string occurrence,
        string audience,
        string headline,
        string body,
        DateTimeOffset occurredAt,
        CancellationToken cancellationToken) =>
        db.Database.IsRelational()
            ? db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT notification.publish_order_notice(
                    {orderId},
                    {kind},
                    {occurrence},
                    ARRAY[{audience}]::text[],
                    {headline},
                    {body},
                    {occurredAt})
                """, cancellationToken)
            : Task.FromResult(0);

    private Task<int> SignalOrderChangedAsync(Guid orderId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return Task.FromResult(0);
        }

        var payload = $"SURVEY_ORDER:{orderId:D}";
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT pg_notify('agridrone_survey_changed', {payload})
            """, cancellationToken);
    }

    private async Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> operation,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "ICaptureFieldCheckinCoordinator cannot execute inside an outer SQL transaction.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var result = await operation(cancellationToken);
            if (result.IsFailure)
            {
                await tx.RollbackAsync(CancellationToken.None);
                return result;
            }

            await tx.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(
                Conflict("CONCURRENCY_CONFLICT", "Dữ liệu đã thay đổi đồng thời. Vui lòng thử lại."));
        }
        catch (PostgresException ex) when (ex.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(
                Conflict("CONCURRENCY_CONFLICT", "Xung đột cập nhật đồng thời. Vui lòng thử lại."));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(
                Conflict("CONCURRENCY_CONFLICT", "Xung đột cập nhật đồng thời. Vui lòng thử lại."));
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private static Result<ValidatedInput> ValidatePreliminaryInput(SubmitFieldCheckinInput input)
    {
        if (input.OrderId == Guid.Empty || input.AttemptId == Guid.Empty)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("OrderId và AttemptId là bắt buộc."));
        }

        if (input.OperationId == Guid.Empty)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("OperationId là bắt buộc."));
        }

        var normalizedStageText = string.IsNullOrWhiteSpace(input.Stage)
            ? "PRE_FLIGHT_CHECKIN"
            : input.Stage.Trim().ToUpperInvariant();
        if (!string.Equals(normalizedStageText, "PRE_FLIGHT_CHECKIN", StringComparison.Ordinal))
        {
            return Result.Failure<ValidatedInput>(
                FieldCheckinErrors.StageUnsupported(input.Stage));
        }

        var normalizedPlatform = input.ClientPlatform?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedPlatform is not ("ANDROID" or "IOS"))
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("ClientPlatform phải là ANDROID hoặc IOS."));
        }

        var normalizedNonce = input.Nonce?.Trim() ?? string.Empty;
        if (normalizedNonce.Length is < 32 or > 64)
        {
            return Result.Failure<ValidatedInput>(
                FieldCheckinErrors.ChallengeInvalid());
        }

        var normalizedSha256 = input.Sha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!IsLowerHex64(normalizedSha256))
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("SHA-256 phải là chuỗi hex 64 ký tự hợp lệ."));
        }

        if (double.IsNaN(input.Latitude) || double.IsInfinity(input.Latitude) || input.Latitude is < -90.0 or > 90.0)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("Latitude phải nằm trong khoảng [-90, 90]."));
        }

        if (double.IsNaN(input.Longitude) || double.IsInfinity(input.Longitude) || input.Longitude is < -180.0 or > 180.0)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("Longitude phải nằm trong khoảng [-180, 180]."));
        }

        if (double.IsNaN(input.HorizontalAccuracyMeters) ||
            double.IsInfinity(input.HorizontalAccuracyMeters) ||
            input.HorizontalAccuracyMeters < 0.0)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("HorizontalAccuracyMeters phải >= 0."));
        }

        if (input.DeviceCapturedAt == default)
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("DeviceCapturedAt là bắt buộc."));
        }

        var deviceCapturedAtUtc = input.DeviceCapturedAt.ToUniversalTime();
        var deviceModel = string.IsNullOrWhiteSpace(input.DeviceModel) ? null : input.DeviceModel.Trim();
        if (deviceModel is { Length: > 120 })
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("DeviceModel không được vượt quá 120 ký tự."));
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note is { Length: > 500 })
        {
            return Result.Failure<ValidatedInput>(
                InvalidInput("Note không được vượt quá 500 ký tự."));
        }

        return Result.Success(new ValidatedInput(
            CaptureFieldEvidenceStage.PreFlightCheckin,
            normalizedNonce,
            normalizedSha256,
            normalizedPlatform,
            deviceCapturedAtUtc,
            deviceModel,
            note));
    }

    private static Result<CaptureFieldEvidenceView> CheckReplayCompatibility(
        CaptureFieldEvidence existing,
        string sha256,
        CaptureFieldEvidenceStage stage) =>
        string.Equals(existing.Sha256, sha256, StringComparison.Ordinal) &&
        existing.Stage == stage
            ? Result.Success(ToEvidenceView(existing, isReplay: true))
            : Result.Failure<CaptureFieldEvidenceView>(FieldCheckinErrors.OperationConflict());

    private bool TryGetActor(out Guid actorId)
    {
        actorId = executionContext.ActorId ?? Guid.Empty;
        return executionContext.IsInitialized && actorId != Guid.Empty;
    }

    private Guid ResolveCorrelationId() =>
        executionContext.CorrelationId != Guid.Empty
            ? executionContext.CorrelationId
            : Guid.CreateVersion7();

    private static bool IsLowerHex64(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is not ((>= '0' and <= '9') or (>= 'a' and <= 'f')))
            {
                return false;
            }
        }

        return true;
    }

    private static FieldCheckinChallengeView ToChallengeView(
        CaptureFieldCheckinChallenge challenge,
        FieldCheckinPolicy policy,
        double allowedRadiusMeters,
        string distanceReferenceSource,
        int existingEvidenceCount,
        bool reused) =>
        new(
            challenge.Id,
            policy.Id,
            policy.VersionNumber,
            challenge.Nonce,
            challenge.IssuedAt,
            challenge.ExpiresAt,
            policy.EnforceCapturedAfterChallenge,
            policy.MaxCaptureAgeSeconds,
            policy.MaxFutureSkewSeconds,
            allowedRadiusMeters,
            distanceReferenceSource,
            policy.MaxGpsAccuracyMeters,
            policy.MaxFileSizeBytes,
            policy.MaxEvidencesPerStagePerAttempt,
            existingEvidenceCount,
            reused);

    private static CaptureFieldEvidenceView ToEvidenceView(
        CaptureFieldEvidence evidence,
        bool isReplay) =>
        new(
            evidence.Id,
            evidence.PolicyVersionId,
            evidence.SurveyOrderId,
            evidence.CaptureAttemptId,
            evidence.Stage,
            evidence.VerificationStatus,
            evidence.VerificationNote,
            evidence.Latitude,
            evidence.Longitude,
            evidence.HorizontalAccuracyMeters,
            evidence.DistanceToFarmMeters,
            evidence.AllowedRadiusMeters,
            evidence.DistanceReferenceSource,
            evidence.IsMockLocationDetected,
            evidence.DeviceCapturedAt,
            evidence.ServerReceivedAt,
            evidence.ClientPlatform,
            evidence.DeviceModel,
            evidence.Sha256,
            evidence.ContentType,
            evidence.FileSizeBytes,
            evidence.Note,
            isReplay);

    private static AppError Forbidden() =>
        AppError.Forbidden("MANAGER_FORBIDDEN", "Actor is not authorized for this field check-in action.");

    private static AppError NotFound(string code, string message) =>
        AppError.NotFound(code, message);

    private static AppError InvalidInput(string message) =>
        AppError.Validation("FIELD_CHECKIN_INVALID_INPUT", message);

    private static AppError Conflict(string code, string message) =>
        AppError.Conflict(code, message);

    private sealed record ValidatedInput(
        CaptureFieldEvidenceStage Stage,
        string Nonce,
        string Sha256,
        string ClientPlatform,
        DateTimeOffset DeviceCapturedAtUtc,
        string? DeviceModel,
        string? Note);

    private sealed record FarmReferenceRow(string? Source, decimal? AreaHectares);

    private sealed record FarmDistanceRow(string? Source, decimal? AreaHectares, double? DistanceMeters);

    private sealed record FarmDistanceReference(string DistanceReferenceSource, double AllowedRadiusMeters);

    private sealed record FarmDistanceCalculation(
        string DistanceReferenceSource,
        double AllowedRadiusMeters,
        double DistanceToFarmMeters);

    private sealed record PolicyEvaluation(
        double DistanceToFarmMeters,
        double AllowedRadiusMeters,
        string DistanceReferenceSource,
        CaptureFieldEvidenceVerificationStatus VerificationStatus,
        string? VerificationNote);
}
