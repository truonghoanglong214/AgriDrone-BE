using System.Data;
using System.Globalization;
using System.Text.Json;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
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

internal sealed class ManagerFlightDeadlineOverrunCoordinator(
    AgriDroneSchemaDbContext db,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    IManagerDeadlineEvidenceStorage evidenceStorage)
    : IManagerFlightDeadlineOverrunCoordinator
{
    public async Task<Result<DeadlineEvidenceUploadResult>> UploadEvidenceAsync(
        Guid orderId,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<DeadlineEvidenceUploadResult>(Forbidden());
        }

        var profileId = await FindActiveManagerProfileIdAsync(actorId, cancellationToken);
        if (profileId is null)
        {
            return Result.Failure<DeadlineEvidenceUploadResult>(Forbidden());
        }

        var activeAssignment = await db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .Where(a => a.SurveyOrderId == orderId &&
                        (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                         a.Status == SurveyOrderManagerAssignmentStatus.Accepted))
            .Select(a => new { a.TenantId, a.SystemManagerProfileId })
            .SingleOrDefaultAsync(cancellationToken);

        if (activeAssignment is null)
        {
            var orderExists = await db.Set<SurveyOrder>()
                .AsNoTracking()
                .AnyAsync(o => o.Id == orderId, cancellationToken);
            return Result.Failure<DeadlineEvidenceUploadResult>(
                orderExists
                    ? Forbidden()
                    : NotFound());
        }

        if (activeAssignment.SystemManagerProfileId != profileId.Value)
        {
            return Result.Failure<DeadlineEvidenceUploadResult>(Forbidden());
        }

        try
        {
            var uploaded = await evidenceStorage.UploadAsync(
                activeAssignment.TenantId,
                orderId,
                content,
                cancellationToken);
            return Result.Success(uploaded);
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<DeadlineEvidenceUploadResult>(
                ManagerFlightDeadlineErrors.EvidenceInvalid(ex.Message));
        }
    }

    public async Task<Result<ManagerDeadlineOverrunView>> SubmitOverrunAsync(
        Guid orderId,
        ManagerDeadlineOverrunKind kind,
        string reasonCode,
        string reasonDescription,
        string evidenceReference,
        string evidenceSummary,
        int? requestedExtensionDays,
        Guid operationId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
        }

        if (operationId == Guid.Empty)
        {
            return Result.Failure<ManagerDeadlineOverrunView>(
                InvalidInput("OperationId is required."));
        }

        var profileId = await FindActiveManagerProfileIdAsync(actorId, cancellationToken);
        if (profileId is null)
        {
            return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
        }

        var preCheck = await db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .Where(a => a.SurveyOrderId == orderId &&
                        (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                         a.Status == SurveyOrderManagerAssignmentStatus.Accepted))
            .Select(a => new { a.Id, a.TenantId, a.SystemManagerProfileId, a.CurrentFlightDeadlineAt })
            .SingleOrDefaultAsync(cancellationToken);

        if (preCheck is null)
        {
            var orderExists = await db.Set<SurveyOrder>()
                .AsNoTracking()
                .AnyAsync(o => o.Id == orderId, cancellationToken);
            return Result.Failure<ManagerDeadlineOverrunView>(
                orderExists
                    ? Conflict("ACTIVE_ASSIGNMENT_REQUIRED", "Đơn hàng không có phân công Manager đang hoạt động.")
                    : NotFound());
        }

        if (preCheck.SystemManagerProfileId != profileId.Value)
        {
            return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
        }

        var trimmedEvidenceRef = evidenceReference?.Trim() ?? string.Empty;
        var existingReplay = await db.Set<ManagerFlightDeadlineOverrun>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.AssignmentId == preCheck.Id && x.OperationId == operationId,
                cancellationToken);
        if (existingReplay is not null)
        {
            return CheckReplayCompatibility(
                existingReplay,
                kind,
                reasonCode,
                reasonDescription,
                trimmedEvidenceRef,
                evidenceSummary,
                requestedExtensionDays);
        }

        if (string.IsNullOrWhiteSpace(trimmedEvidenceRef) ||
            !await evidenceStorage.ExistsAsync(preCheck.TenantId, orderId, trimmedEvidenceRef, cancellationToken))
        {
            return Result.Failure<ManagerDeadlineOverrunView>(
                ManagerFlightDeadlineErrors.EvidenceInvalid(
                    "Tệp minh chứng trên MinIO không tồn tại hoặc không thuộc đơn khảo sát này."));
        }

        return await ExecuteInTransactionAsync<ManagerDeadlineOverrunView>(
            async token =>
            {
                var order = await LockOrderAsync(orderId, token);
                if (order is null)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(NotFound());
                }

                var assignment = await LockActiveAssignmentAsync(orderId, token);
                if (assignment is null || assignment.SystemManagerProfileId != profileId.Value)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
                }

                var replayInsideTx = await db.Set<ManagerFlightDeadlineOverrun>()
                    .SingleOrDefaultAsync(
                        x => x.AssignmentId == assignment.Id && x.OperationId == operationId,
                        token);
                if (replayInsideTx is not null)
                {
                    return CheckReplayCompatibility(
                        replayInsideTx,
                        kind,
                        reasonCode,
                        reasonDescription,
                        trimmedEvidenceRef,
                        evidenceSummary,
                        requestedExtensionDays);
                }

                var now = timeProvider.GetUtcNow();
                if (kind == ManagerDeadlineOverrunKind.ExtensionRequest &&
                    !assignment.CanRequestExtension(now))
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict("MANAGER_FLIGHT_NOT_STARTED",
                            "Chỉ được xin gia hạn sau khi nhận đơn và đến giờ bắt đầu lịch bay khách đã xác nhận."));
                }

                if (assignment.CurrentFlightDeadlineAt is not { } currentDeadline)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict("ASSIGNMENT_DEADLINE_MISSING", "Phân công hiện tại chưa có hạn bay để gửi báo cáo."));
                }

                if (kind == ManagerDeadlineOverrunKind.OverrunExplanation && now <= currentDeadline)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict(
                            "MANAGER_ORDER_NOT_OVERDUE",
                            $"Đơn khảo sát chưa quá hạn hoàn thành lịch bay ({currentDeadline:O}). Nếu cần thêm thời gian, vui lòng gửi yêu cầu gia hạn (EXTENSION_REQUEST)."));
                }

                ManagerFlightDeadlineOverrun overrun;
                try
                {
                    overrun = ManagerFlightDeadlineOverrun.Create(
                        Guid.CreateVersion7(),
                        assignment.Id,
                        order.Id,
                        order.TenantId,
                        order.FarmId,
                        assignment.SystemManagerProfileId,
                        kind,
                        reasonCode,
                        reasonDescription,
                        trimmedEvidenceRef,
                        evidenceSummary,
                        currentDeadline,
                        requestedExtensionDays,
                        operationId,
                        actorId,
                        now);
                }
                catch (SurveyDomainException ex)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        InvalidInput(ex.Message));
                }

                db.Set<ManagerFlightDeadlineOverrun>().Add(overrun);

                using var newData = JsonSerializer.SerializeToDocument(new
                {
                    overrun.Id,
                    overrun.AssignmentId,
                    overrun.SurveyOrderId,
                    Kind = overrun.Kind.ToString(),
                    overrun.ReasonCode,
                    overrun.EvidenceReference,
                    overrun.OverdueDurationMinutes,
                    overrun.RequestedExtensionDays
                });

                db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                    order.TenantId,
                    order.FarmId,
                    actorId,
                    ResolveCorrelationId(),
                    nameof(ManagerFlightDeadlineOverrun),
                    overrun.Id,
                    "SUBMIT_DEADLINE_OVERRUN",
                    null,
                    newData,
                    now));

                await db.SaveChangesAsync(token);

                var noticeHeadline = kind == ManagerDeadlineOverrunKind.ExtensionRequest
                    ? "Manager xin gia hạn hạn bay"
                    : "Manager gửi giải trình quá hạn bay";
                var noticeBody = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Đơn {order.OrderNumber}: {overrun.ReasonCode} - {overrun.EvidenceSummary}");

                await PublishOrderNoticeAsync(
                    order.Id,
                    "SURVEY_DEADLINE_OVERRUN_SUBMITTED",
                    overrun.Id.ToString("D"),
                    "ADMIN",
                    noticeHeadline,
                    noticeBody,
                    now,
                    token);
                await SignalOrderChangedAsync(order.Id, token);

                return Result.Success(ToView(overrun, isReplay: false));
            },
            cancellationToken);
    }

    public async Task<Result<ManagerDeadlineOverrunView>> DecideOverrunAsync(
        Guid orderId,
        Guid overrunId,
        bool approved,
        string? reviewNote,
        int? approvedExtensionDays,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
        }

        var trimmedNote = reviewNote?.Trim() ?? string.Empty;
        if (trimmedNote.Length is < 1 or > 500)
        {
            return Result.Failure<ManagerDeadlineOverrunView>(
                InvalidInput("ReviewNote must be between 1 and 500 characters."));
        }

        // Verify storage outside the row locks. The evidence reference is immutable.
        if (approved)
        {
            if (!await IsActiveAdminAsync(actorId, cancellationToken))
            {
                return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
            }

            var proof = await db.Set<ManagerFlightDeadlineOverrun>().AsNoTracking()
                .Where(o => o.Id == overrunId && o.SurveyOrderId == orderId)
                .Select(o => new { o.TenantId, o.EvidenceReference })
                .SingleOrDefaultAsync(cancellationToken);
            if (proof is null)
            {
                return Result.Failure<ManagerDeadlineOverrunView>(
                    AppError.NotFound("ManagerDeadlineOverrun.NotFound", "Hồ sơ quá hạn / gia hạn không tồn tại."));
            }

            if (!await evidenceStorage.ExistsAsync(proof.TenantId, orderId, proof.EvidenceReference, cancellationToken))
            {
                return Result.Failure<ManagerDeadlineOverrunView>(
                    ManagerFlightDeadlineErrors.EvidenceInvalid("Không tìm thấy tệp minh chứng để phê duyệt."));
            }
        }

        return await ExecuteInTransactionAsync<ManagerDeadlineOverrunView>(
            async token =>
            {
                if (!await IsActiveAdminAsync(actorId, token))
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(Forbidden());
                }

                // ADR 0020 Rank 0: Lock active policy BEFORE Rank 2 order/assignment locks
                var activePolicy = await db.Set<ManagerFlightDeadlinePolicy>()
                    .FromSqlInterpolated($"""
                        SELECT p.* FROM survey.manager_flight_deadline_policies p
                        WHERE p.effective_to IS NULL
                        ORDER BY p.version_number DESC
                        LIMIT 1
                        FOR SHARE OF p
                        """)
                    .SingleOrDefaultAsync(token);

                var order = await LockOrderAsync(orderId, token);
                if (order is null)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(NotFound());
                }

                var overrun = await db.Set<ManagerFlightDeadlineOverrun>()
                    .FromSqlInterpolated($"""
                        SELECT o.* FROM survey.manager_flight_deadline_overruns o
                        WHERE o.id = {overrunId} AND o.survey_order_id = {orderId}
                        FOR UPDATE OF o
                        """)
                    .SingleOrDefaultAsync(token);
                if (overrun is null)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        AppError.NotFound("ManagerDeadlineOverrun.NotFound", "Hồ sơ quá hạn / gia hạn không tồn tại."));
                }

                var assignment = await db.Set<SurveyOrderManagerAssignment>()
                    .FromSqlInterpolated($"""
                        SELECT a.* FROM survey.survey_order_manager_assignments a
                        WHERE a.id = {overrun.AssignmentId}
                        FOR UPDATE OF a
                        """)
                    .SingleOrDefaultAsync(token);
                if (assignment is null)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict("ASSIGNMENT_NOT_FOUND", "Không tìm thấy phân công liên kết."));
                }

                if (overrun.ReviewStatus != ManagerDeadlineOverrunReviewStatus.PendingAdminReview)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict("DEADLINE_OVERRUN_ALREADY_DECIDED", "Hồ sơ quá hạn / gia hạn đã được Admin xử lý."));
                }

                var now = timeProvider.GetUtcNow();
                using var oldData = JsonSerializer.SerializeToDocument(new
                {
                    ReviewStatus = overrun.ReviewStatus.ToString(),
                    assignment.CurrentFlightDeadlineAt,
                    assignment.DeadlineLocalDate
                });

                try
                {
                    if (approved)
                    {
                        if (overrun.Kind == ManagerDeadlineOverrunKind.ExtensionRequest)
                        {
                            if (!assignment.IsActive || assignment.CurrentFlightDeadlineAt is not { } currentDeadline)
                            {
                                return Result.Failure<ManagerDeadlineOverrunView>(
                                    Conflict("ASSIGNMENT_NOT_ACTIVE", "Chỉ có thể gia hạn cho phân công Manager đang hoạt động và có hạn bay."));
                            }

                            if (!assignment.CanRequestExtension(now) ||
                                overrun.SubmittedAt < assignment.FlightDeadlineStartAt ||
                                overrun.DeadlineAtSubmissionUtc != currentDeadline)
                            {
                                return Result.Failure<ManagerDeadlineOverrunView>(
                                    Conflict("MANAGER_EXTENSION_OUTDATED",
                                        "Yêu cầu được gửi trước giờ bắt đầu hoặc hạn bay đã thay đổi. Vui lòng gửi lại."));
                            }

                            var days = approvedExtensionDays ?? overrun.RequestedExtensionDays ?? 0;
                            if (days is < 1 or > 180)
                            {
                                return Result.Failure<ManagerDeadlineOverrunView>(
                                    InvalidInput("ApprovedExtensionDays must be between 1 and 180."));
                            }

                            var tzId = assignment.DeadlineTimeZoneId ?? activePolicy?.TimeZoneId ?? "Asia/Ho_Chi_Minh";
                            var extended = ManagerFlightDeadlineCalculator.Extend(currentDeadline, now, days, tzId);

                            assignment.ApplyApprovedDeadlineExtension(
                                extended.DeadlineAtUtc,
                                extended.DeadlineLocalDate,
                                days,
                                now);
                            overrun.Approve(actorId, trimmedNote, days, extended.DeadlineAtUtc, now);
                        }
                        else
                        {
                            overrun.Approve(actorId, trimmedNote, null, null, now);
                        }
                    }
                    else
                    {
                        overrun.Reject(actorId, trimmedNote, now);
                    }
                }
                catch (SurveyDomainException ex)
                {
                    return Result.Failure<ManagerDeadlineOverrunView>(
                        Conflict(ex.Code, ex.Message));
                }

                using var newData = JsonSerializer.SerializeToDocument(new
                {
                    ReviewStatus = overrun.ReviewStatus.ToString(),
                    overrun.ApprovedExtensionDays,
                    overrun.NewFlightDeadlineAt,
                    overrun.ReviewNote,
                    assignment.CurrentFlightDeadlineAt,
                    assignment.DeadlineLocalDate
                });

                db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                    order.TenantId,
                    order.FarmId,
                    actorId,
                    ResolveCorrelationId(),
                    nameof(ManagerFlightDeadlineOverrun),
                    overrun.Id,
                    approved ? "APPROVE_DEADLINE_OVERRUN" : "REJECT_DEADLINE_OVERRUN",
                    oldData,
                    newData,
                    now));

                await db.SaveChangesAsync(token);

                var decisionLabel = approved ? "đã được chấp thuận" : "đã bị từ chối";
                var headline = overrun.Kind == ManagerDeadlineOverrunKind.ExtensionRequest
                    ? $"Yêu cầu gia hạn hạn bay {decisionLabel}"
                    : $"Giải trình quá hạn bay {decisionLabel}";
                await PublishOrderNoticeAsync(
                    order.Id,
                    "SURVEY_DEADLINE_OVERRUN_DECIDED",
                    overrun.Id.ToString("D") + ":decided",
                    "MANAGER",
                    headline,
                    trimmedNote,
                    now,
                    token);
                await SignalOrderChangedAsync(order.Id, token);

                return Result.Success(ToView(overrun, isReplay: false));
            },
            cancellationToken);
    }

    public async Task<Result<IReadOnlyList<ManagerDeadlineOverrunView>>> GetOrderOverrunsAsync(
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<IReadOnlyList<ManagerDeadlineOverrunView>>(Forbidden());
        }

        var orderExists = await db.Set<SurveyOrder>()
            .AsNoTracking()
            .AnyAsync(o => o.Id == orderId, cancellationToken);
        if (!orderExists)
        {
            return Result.Failure<IReadOnlyList<ManagerDeadlineOverrunView>>(NotFound());
        }

        if (!await CanReadOrderOverrunsAsync(orderId, actorId, cancellationToken))
        {
            return Result.Failure<IReadOnlyList<ManagerDeadlineOverrunView>>(Forbidden());
        }

        var items = await db.Set<ManagerFlightDeadlineOverrun>()
            .AsNoTracking()
            .Where(o => o.SurveyOrderId == orderId)
            .OrderByDescending(o => o.SubmittedAt)
            .ThenByDescending(o => o.Id)
            .ToListAsync(cancellationToken);

        return Result.Success<IReadOnlyList<ManagerDeadlineOverrunView>>(
            items.Select(x => ToView(x, isReplay: false)).ToArray());
    }

    public async Task<Result<Uri>> GetEvidenceDownloadUriAsync(
        Guid orderId,
        Guid overrunId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<Uri>(Forbidden());
        }

        if (!await CanReadOrderOverrunsAsync(orderId, actorId, cancellationToken))
        {
            return Result.Failure<Uri>(Forbidden());
        }

        var overrun = await db.Set<ManagerFlightDeadlineOverrun>()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == overrunId && x.SurveyOrderId == orderId, cancellationToken);
        if (overrun is null)
        {
            return Result.Failure<Uri>(
                AppError.NotFound("ManagerDeadlineOverrun.NotFound", "Hồ sơ quá hạn / gia hạn không tồn tại."));
        }

        if (!await evidenceStorage.ExistsAsync(overrun.TenantId, overrun.SurveyOrderId, overrun.EvidenceReference, cancellationToken))
        {
            return Result.Failure<Uri>(
                ManagerFlightDeadlineErrors.EvidenceInvalid("Không tìm thấy tệp minh chứng trên MinIO."));
        }

        var uri = await evidenceStorage.GetDownloadUriAsync(overrun.EvidenceReference, cancellationToken);
        return Result.Success(uri);
    }

    private static Result<ManagerDeadlineOverrunView> CheckReplayCompatibility(
        ManagerFlightDeadlineOverrun existing,
        ManagerDeadlineOverrunKind kind,
        string reasonCode,
        string reasonDescription,
        string evidenceReference,
        string evidenceSummary,
        int? requestedExtensionDays)
    {
        var normalizedReasonCode = reasonCode?.Trim().ToUpperInvariant() ?? string.Empty;
        var trimmedDesc = reasonDescription?.Trim() ?? string.Empty;
        var trimmedRef = evidenceReference?.Trim() ?? string.Empty;
        var trimmedSummary = evidenceSummary?.Trim() ?? string.Empty;

        var matches = existing.Kind == kind &&
                      string.Equals(existing.ReasonCode, normalizedReasonCode, StringComparison.Ordinal) &&
                      string.Equals(existing.ReasonDescription, trimmedDesc, StringComparison.Ordinal) &&
                      string.Equals(existing.EvidenceReference, trimmedRef, StringComparison.Ordinal) &&
                      string.Equals(existing.EvidenceSummary, trimmedSummary, StringComparison.Ordinal) &&
                      existing.RequestedExtensionDays == requestedExtensionDays;

        return matches
            ? Result.Success(ToView(existing, isReplay: true))
            : Result.Failure<ManagerDeadlineOverrunView>(
                Conflict("OPERATION_CONFLICT", "The operation identifier was already used for another deadline overrun payload."));
    }

    private async Task<bool> CanReadOrderOverrunsAsync(Guid orderId, Guid actorId, CancellationToken cancellationToken)
    {
        if (await IsActiveAdminAsync(actorId, cancellationToken))
        {
            return true;
        }

        var profileId = await FindActiveManagerProfileIdAsync(actorId, cancellationToken);
        if (profileId is null)
        {
            return false;
        }

        return await db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .AnyAsync(a => a.SurveyOrderId == orderId && a.SystemManagerProfileId == profileId.Value, cancellationToken);
    }

    private async Task<Guid?> FindActiveManagerProfileIdAsync(Guid actorId, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<Guid?>($"""
            SELECT p.id AS "Value"
            FROM identity.system_manager_profiles p
            JOIN identity.users u ON u.id = p.user_id
            WHERE p.user_id = {actorId}
              AND p.status = 'ACTIVE'
              AND u.status = 'ACTIVE'
              AND u.deleted_at IS NULL
            LIMIT 1
            """)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<bool> IsActiveAdminAsync(Guid actorId, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value"
            FROM identity.users u
            JOIN identity.user_roles ur ON ur.user_id = u.id
            JOIN identity.roles r ON r.id = ur.role_id
            WHERE u.id = {actorId}
              AND u.status = 'ACTIVE'
              AND u.deleted_at IS NULL
              AND r.code = 'SYSTEM_ADMIN'
            LIMIT 1
            """)
            .AnyAsync(cancellationToken);

    private Task<SurveyOrder?> LockOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>()
            .FromSqlInterpolated($"""
                SELECT o.*, o.xmin FROM survey.survey_orders o
                WHERE o.id = {orderId}
                FOR UPDATE OF o
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<SurveyOrderManagerAssignment?> LockActiveAssignmentAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrderManagerAssignment>()
            .FromSqlInterpolated($"""
                SELECT a.* FROM survey.survey_order_manager_assignments a
                WHERE a.survey_order_id = {orderId}
                  AND a.status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)
                FOR UPDATE OF a
                """)
            .SingleOrDefaultAsync(cancellationToken);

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
                "IManagerFlightDeadlineOverrunCoordinator cannot execute inside an outer SQL transaction.");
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
                Conflict("CONCURRENCY_CONFLICT", "Dữ liệu đã thay đổi đồng thời. Vui lòng tải lại và thử lại."));
        }
        catch (PostgresException ex) when (ex.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(
                Conflict("CONCURRENCY_CONFLICT", "Xung đột cập nhật đồng thời. Vui lòng tải lại và thử lại."));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(
                Conflict("CONCURRENCY_CONFLICT", "Xung đột cập nhật đồng thời. Vui lòng tải lại và thử lại."));
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private bool TryGetActor(out Guid actorId)
    {
        actorId = executionContext.ActorId ?? Guid.Empty;
        return executionContext.IsInitialized && actorId != Guid.Empty;
    }

    private Guid ResolveCorrelationId() =>
        executionContext.CorrelationId != Guid.Empty
            ? executionContext.CorrelationId
            : Guid.CreateVersion7();

    private static ManagerDeadlineOverrunView ToView(ManagerFlightDeadlineOverrun item, bool isReplay) =>
        new(
            item.Id,
            item.AssignmentId,
            item.SurveyOrderId,
            item.SystemManagerProfileId,
            item.Kind,
            item.ReasonCode,
            item.ReasonDescription,
            item.EvidenceReference,
            item.EvidenceSummary,
            item.OverdueDurationMinutes,
            item.DeadlineAtSubmissionUtc,
            item.RequestedExtensionDays,
            item.OperationId,
            item.SubmittedBy,
            item.SubmittedAt,
            item.ReviewStatus,
            item.ReviewedBy,
            item.ReviewedAt,
            item.ReviewNote,
            item.ApprovedExtensionDays,
            item.NewFlightDeadlineAt,
            isReplay);

    private static AppError Forbidden() =>
        AppError.Forbidden("ManagerDeadlineOverrun.Forbidden", "Actor is not authorized for this deadline overrun action.");

    private static AppError NotFound() =>
        AppError.NotFound("ManagerDeadlineOverrun.NotFound", "Survey order was not found.");

    private static AppError InvalidInput(string message) =>
        AppError.Validation("ManagerDeadlineOverrun.InvalidInput", message);

    private static AppError Conflict(string code, string message) =>
        AppError.Conflict(code, message);
}
