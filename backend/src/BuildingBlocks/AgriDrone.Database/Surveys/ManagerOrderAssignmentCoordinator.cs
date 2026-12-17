using System.Data;
using System.Text.Json;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Missions.Domain.Missions;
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

internal sealed class ManagerOrderAssignmentCoordinator(
    AgriDroneSchemaDbContext db,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    IManagerDeadlineEvidenceStorage? evidenceStorage = null) : IManagerOrderAssignmentCoordinator
{
    public Task<Result<ManagerOrderAssignmentActionView>> AcceptOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string? note,
        CancellationToken cancellationToken = default) =>
        ExecuteInTransactionAsync(
            async (actorId, profileId, token) =>
            {
                if (orderId == Guid.Empty || operationId == Guid.Empty)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        InvalidInput("OrderId and OperationId are required."));
                }

                var normalizedNote = NormalizeOptionalNote(note);
                if (note is not null && normalizedNote?.Length > 500)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        InvalidInput("Accept note cannot exceed 500 characters."));
                }

                // ADR 0020 Rank 1: Lock SystemManagerProfile BEFORE SurveyOrder Rank 2
                var profile = await LockProfileAsync(profileId, forUpdate: false, token);
                if (profile is null || profile.Status != SystemManagerProfileStatus.Active)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                var order = await LockOrderAsync(orderId, token);
                if (order is null)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(NotFound());
                }

                if (order.Scope != ContractScope.V3)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_ASSIGNMENT_V3_ONLY", "Manager order acceptance applies only to V3 survey orders."));
                }

                var replayAssignment = await db.Set<SurveyOrderManagerAssignment>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        a => a.SurveyOrderId == orderId &&
                             (a.AcceptOperationId == operationId ||
                              a.RejectOperationId == operationId ||
                              a.CheckoutOperationId == operationId),
                        token);
                if (replayAssignment is not null)
                {
                    return replayAssignment.AcceptOperationId == operationId &&
                           replayAssignment.SystemManagerProfileId == profile.Id &&
                           string.Equals(replayAssignment.AcceptNote, normalizedNote, StringComparison.Ordinal)
                        ? Result.Success(ToView(replayAssignment, order, profile.Availability, isReplay: true))
                        : Result.Failure<ManagerOrderAssignmentActionView>(
                            Conflict("OPERATION_CONFLICT", "The operation identifier was already used for another manager action."));
                }

                if (order.Version != expectedOrderVersion)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("ORDER_VERSION_CONFLICT", $"Expected order version {expectedOrderVersion}, actual {order.Version}."));
                }

                if (order.Status is SurveyOrderStatus.Cancelled or SurveyOrderStatus.Completed)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("ORDER_TERMINAL", "Cannot accept an order that is already completed or cancelled."));
                }

                var assignment = await LockActiveAssignmentAsync(orderId, token);
                if (assignment is null || assignment.SystemManagerProfileId != profile.Id)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                if (assignment.Status != SurveyOrderManagerAssignmentStatus.Assigned)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_ASSIGNMENT_ALREADY_ACCEPTED", "The current assignment is already accepted or no longer pending."));
                }

                var now = timeProvider.GetUtcNow();
                using var oldData = Snapshot(assignment, profile.Availability);
                try
                {
                    assignment.Accept(operationId, normalizedNote, now);
                }
                catch (SurveyDomainException ex)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Conflict(ex.Code, ex.Message));
                }

                using var newData = Snapshot(assignment, profile.Availability);
                db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                    order.TenantId,
                    order.FarmId,
                    actorId,
                    ResolveCorrelationId(),
                    nameof(SurveyOrderManagerAssignment),
                    assignment.Id,
                    "MANAGER_ACCEPT_ORDER",
                    oldData,
                    newData,
                    now));

                await db.SaveChangesAsync(token);
                await PublishOrderNoticeAsync(
                    order.Id,
                    "SURVEY_ORDER_MANAGER_ACCEPTED",
                    assignment.Id.ToString("D"),
                    "ADMIN",
                    "Manager đã nhận đơn khảo sát",
                    "Manager đã xác nhận nhận đơn và sẽ sớm đề xuất lịch bay.",
                    now,
                    token);
                await SignalOrderChangedAsync(order.Id, token);

                return Result.Success(ToView(assignment, order, profile.Availability, isReplay: false));
            },
            cancellationToken);

    public Task<Result<ManagerOrderAssignmentActionView>> DeclineOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string reason,
        CancellationToken cancellationToken = default) =>
        ExecuteInTransactionAsync(
            async (actorId, profileId, token) =>
            {
                var trimmedReason = reason?.Trim() ?? string.Empty;
                if (orderId == Guid.Empty ||
                    operationId == Guid.Empty ||
                    trimmedReason.Length is < 1 or > 500)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        InvalidInput("OrderId, OperationId and Reason (1..500 chars) are required."));
                }

                // ADR 0020 Rank 1: Lock SystemManagerProfile FOR UPDATE BEFORE SurveyOrder Rank 2
                var profile = await LockProfileAsync(profileId, forUpdate: true, token);
                if (profile is null || profile.Status != SystemManagerProfileStatus.Active)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                var order = await LockOrderAsync(orderId, token);
                if (order is null)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(NotFound());
                }

                if (order.Scope != ContractScope.V3)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_ASSIGNMENT_V3_ONLY", "Manager order decline applies only to V3 survey orders."));
                }

                var replayAssignment = await db.Set<SurveyOrderManagerAssignment>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        a => a.SurveyOrderId == orderId &&
                             (a.AcceptOperationId == operationId ||
                              a.RejectOperationId == operationId ||
                              a.CheckoutOperationId == operationId),
                        token);
                if (replayAssignment is not null)
                {
                    return replayAssignment.RejectOperationId == operationId &&
                           replayAssignment.SystemManagerProfileId == profile.Id &&
                           string.Equals(replayAssignment.RejectionReason, trimmedReason, StringComparison.Ordinal)
                        ? Result.Success(ToView(replayAssignment, order, profile.Availability, isReplay: true))
                        : Result.Failure<ManagerOrderAssignmentActionView>(
                            Conflict("OPERATION_CONFLICT", "The operation identifier was already used for another manager action."));
                }

                if (order.Version != expectedOrderVersion)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("ORDER_VERSION_CONFLICT", $"Expected order version {expectedOrderVersion}, actual {order.Version}."));
                }

                if (order.Status is SurveyOrderStatus.Cancelled or SurveyOrderStatus.Completed)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("ORDER_TERMINAL", "Cannot decline an order that is already completed or cancelled."));
                }

                var assignment = await LockActiveAssignmentAsync(orderId, token);
                if (assignment is null || assignment.SystemManagerProfileId != profile.Id)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                if (assignment.Status != SurveyOrderManagerAssignmentStatus.Assigned)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_CANNOT_DECLINE_AFTER_ACCEPT", "Manager cannot decline an order after already accepting it."));
                }

                var hasBlockingAppointment = await db.Set<SurveyAppointment>()
                    .AsNoTracking()
                    .AnyAsync(
                        a => a.SurveyOrderId == orderId &&
                             (a.Status == SurveyAppointmentStatus.Proposed ||
                              a.Status == SurveyAppointmentStatus.Confirmed ||
                              a.Status == SurveyAppointmentStatus.RescheduleRequested),
                        token);
                var hasActiveAttempt = await db.Set<CaptureAttempt>()
                    .AsNoTracking()
                    .AnyAsync(
                        a => a.OrderId == orderId && a.Status != CaptureAttemptStatus.Cancelled,
                        token);
                if (hasBlockingAppointment || hasActiveAttempt)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_DECLINE_BLOCKED_BY_FLIGHT_WORKFLOW", "Cannot decline an order that already has active flight appointments or capture attempts."));
                }

                var now = timeProvider.GetUtcNow();
                using var oldData = Snapshot(assignment, profile.Availability);
                try
                {
                    assignment.Decline(operationId, trimmedReason, now);
                }
                catch (SurveyDomainException ex)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Conflict(ex.Code, ex.Message));
                }

                order.ClearAssignedManager();
                profile.ReleaseBusyToAvailable(now);

                using var newData = Snapshot(assignment, profile.Availability);
                db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                    order.TenantId,
                    order.FarmId,
                    actorId,
                    ResolveCorrelationId(),
                    nameof(SurveyOrderManagerAssignment),
                    assignment.Id,
                    "MANAGER_DECLINE_ORDER",
                    oldData,
                    newData,
                    now));

                await db.SaveChangesAsync(token);
                await PublishOrderNoticeAsync(
                    order.Id,
                    "SURVEY_ORDER_MANAGER_DECLINED",
                    assignment.Id.ToString("D"),
                    "ADMIN",
                    "Manager từ chối nhận đơn khảo sát",
                    $"Manager từ chối nhận đơn ({trimmedReason}). Vui lòng gán Manager khác.",
                    now,
                    token);
                await SignalOrderChangedAsync(order.Id, token);

                return Result.Success(ToView(assignment, order, profile.Availability, isReplay: false));
            },
            cancellationToken);

    public async Task<Result<ManagerOrderAssignmentActionView>> CheckoutOrderAsync(
        Guid orderId,
        uint expectedOrderVersion,
        Guid operationId,
        string? note,
        CancellationToken cancellationToken = default)
    {
        // Pre-verify MinIO evidence OUTSIDE the SQL transaction so no network I/O runs while holding DB locks.
        string? preVerifiedOverrunRef = null;
        if (orderId != Guid.Empty && evidenceStorage is not null)
        {
            var preAssignment = await db.Set<SurveyOrderManagerAssignment>()
                .AsNoTracking()
                .Where(a => a.SurveyOrderId == orderId &&
                            a.Status == SurveyOrderManagerAssignmentStatus.Accepted &&
                            a.CurrentFlightDeadlineAt.HasValue)
                .Select(a => new { a.Id, a.TenantId, a.SurveyOrderId, a.CurrentFlightDeadlineAt })
                .SingleOrDefaultAsync(cancellationToken);

            if (preAssignment?.CurrentFlightDeadlineAt is { } preDeadline)
            {
                var candidateRef = await db.Set<ManagerFlightDeadlineOverrun>()
                    .AsNoTracking()
                    .Where(x => x.AssignmentId == preAssignment.Id &&
                                x.Kind == ManagerDeadlineOverrunKind.OverrunExplanation &&
                                x.DeadlineAtSubmissionUtc == preDeadline &&
                                x.ReviewStatus != ManagerDeadlineOverrunReviewStatus.Rejected)
                    .OrderByDescending(x => x.SubmittedAt)
                    .Select(x => x.EvidenceReference)
                    .FirstOrDefaultAsync(cancellationToken);

                if (!string.IsNullOrWhiteSpace(candidateRef) &&
                    await evidenceStorage.ExistsAsync(
                        preAssignment.TenantId,
                        preAssignment.SurveyOrderId,
                        candidateRef,
                        cancellationToken))
                {
                    preVerifiedOverrunRef = candidateRef;
                }
            }
        }

        return await ExecuteInTransactionAsync(
            async (actorId, profileId, token) =>
            {
                if (orderId == Guid.Empty || operationId == Guid.Empty)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        InvalidInput("OrderId and OperationId are required."));
                }

                var normalizedNote = NormalizeOptionalNote(note);
                if (note is not null && normalizedNote?.Length > 500)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        InvalidInput("Checkout note cannot exceed 500 characters."));
                }

                // ADR 0020 Rank 1: Lock SystemManagerProfile FOR UPDATE BEFORE SurveyOrder Rank 2
                var profile = await LockProfileAsync(profileId, forUpdate: true, token);
                if (profile is null || profile.Status != SystemManagerProfileStatus.Active)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                var order = await LockOrderAsync(orderId, token);
                if (order is null)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(NotFound());
                }

                if (order.Scope != ContractScope.V3)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_ASSIGNMENT_V3_ONLY", "Manager checkout applies only to V3 survey orders."));
                }

                var replayAssignment = await db.Set<SurveyOrderManagerAssignment>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        a => a.SurveyOrderId == orderId &&
                             (a.AcceptOperationId == operationId ||
                              a.RejectOperationId == operationId ||
                              a.CheckoutOperationId == operationId),
                        token);
                if (replayAssignment is not null)
                {
                    return replayAssignment.CheckoutOperationId == operationId &&
                           replayAssignment.SystemManagerProfileId == profile.Id &&
                           string.Equals(replayAssignment.CheckoutNote, normalizedNote, StringComparison.Ordinal)
                        ? Result.Success(ToView(replayAssignment, order, profile.Availability, isReplay: true))
                        : Result.Failure<ManagerOrderAssignmentActionView>(
                            Conflict("OPERATION_CONFLICT", "The operation identifier was already used for another manager action."));
                }

                if (order.Version != expectedOrderVersion)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("ORDER_VERSION_CONFLICT", $"Expected order version {expectedOrderVersion}, actual {order.Version}."));
                }

                var assignment = await LockActiveAssignmentAsync(orderId, token);
                if (assignment is null || assignment.SystemManagerProfileId != profile.Id)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
                }

                if (assignment.Status != SurveyOrderManagerAssignmentStatus.Accepted)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_ACCEPTANCE_REQUIRED", "Manager must accept the order before checking out."));
                }

                // ADR 0020 Rank 7/8: Lock CaptureAttempts and DroneMissions after Rank 2 Order lock
                var attempts = await db.Set<CaptureAttempt>()
                    .FromSqlInterpolated($"""
                        SELECT ca.* FROM survey.capture_attempts ca
                        WHERE ca.order_id = {orderId}
                        FOR UPDATE OF ca
                        """)
                    .ToListAsync(token);
                var missions = await db.Set<DroneMission>()
                    .FromSqlInterpolated($"""
                        SELECT dm.*, dm.xmin FROM mission.drone_missions dm
                        WHERE dm.survey_order_id = {orderId}
                        FOR UPDATE OF dm
                        """)
                    .ToListAsync(token);

                var now = timeProvider.GetUtcNow();

                var hasInFlightCapture =
                    order.Status == SurveyOrderStatus.Capturing ||
                    attempts.Any(a => a.Status == CaptureAttemptStatus.InFlight) ||
                    missions.Any(m => m.Status == MissionStatus.InFlight);
                if (hasInFlightCapture)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict("MANAGER_CHECKOUT_NOT_ELIGIBLE", "Không thể checkout khi chuyến bay khảo sát đang thực hiện (IN_FLIGHT)."));
                }

                var isOrderInPostFlightOrLaterStage = order.Status is
                    SurveyOrderStatus.AwaitingInputReview or
                    SurveyOrderStatus.AwaitingProcessing or
                    SurveyOrderStatus.Processing or
                    SurveyOrderStatus.AwaitingSettlement or
                    SurveyOrderStatus.Completed or
                    SurveyOrderStatus.Cancelled;

                var hasUnfinishedAttempt = attempts.Any(a => a.Status is
                    CaptureAttemptStatus.Planned or
                    CaptureAttemptStatus.PreflightReady or
                    CaptureAttemptStatus.InFlight or
                    CaptureAttemptStatus.AwaitingUpload or
                    CaptureAttemptStatus.ReflightRequired or
                    CaptureAttemptStatus.FlightFailed);

                if (!isOrderInPostFlightOrLaterStage || hasUnfinishedAttempt)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(
                        Conflict(
                            "MANAGER_CHECKOUT_NOT_ELIGIBLE",
                            $"Chưa đủ điều kiện checkout giải phóng lịch rảnh tại trạng thái đơn '{order.Status}'. Đơn phải hoàn tất bay và đóng gói dữ liệu đầu vào trước khi checkout."));
                }

                if (assignment.CurrentFlightDeadlineAt is { } flightDeadline && now > flightDeadline)
                {
                    var latestOverrunRef = await db.Set<ManagerFlightDeadlineOverrun>()
                        .AsNoTracking()
                        .Where(x => x.AssignmentId == assignment.Id &&
                                    x.Kind == ManagerDeadlineOverrunKind.OverrunExplanation &&
                                    x.DeadlineAtSubmissionUtc == flightDeadline &&
                                    x.ReviewStatus != ManagerDeadlineOverrunReviewStatus.Rejected)
                        .OrderByDescending(x => x.SubmittedAt)
                        .Select(x => x.EvidenceReference)
                        .FirstOrDefaultAsync(token);

                    if (string.IsNullOrWhiteSpace(latestOverrunRef))
                    {
                        return Result.Failure<ManagerOrderAssignmentActionView>(
                            ManagerFlightDeadlineErrors.OverrunEvidenceRequired(
                                $"Đơn khảo sát đã quá hạn hoàn thành lịch bay ({flightDeadline:O}). Manager phải upload minh chứng lên MinIO và gửi giải trình quá hạn (OVERRUN_EXPLANATION) trước khi checkout giải phóng lịch rảnh."));
                    }

                    if (evidenceStorage is not null &&
                        !string.Equals(latestOverrunRef, preVerifiedOverrunRef, StringComparison.Ordinal))
                    {
                        return Result.Failure<ManagerOrderAssignmentActionView>(
                            ManagerFlightDeadlineErrors.OverrunEvidenceRequired(
                                $"Minh chứng giải trình quá hạn trên MinIO chưa được xác thực cho hạn bay ({flightDeadline:O}). Vui lòng kiểm tra lại tệp minh chứng và thử lại."));
                    }
                }

                using var oldData = Snapshot(assignment, profile.Availability);
                try
                {
                    assignment.CheckOut(operationId, normalizedNote, now);
                }
                catch (SurveyDomainException ex)
                {
                    return Result.Failure<ManagerOrderAssignmentActionView>(Conflict(ex.Code, ex.Message));
                }

                // Keep order.AssignedSystemManagerProfileId so manager continues review/invoice steps on this order,
                // while releasing profile availability back to Available (if Busy) for new flight assignments.
                profile.ReleaseBusyToAvailable(now);

                using var newData = Snapshot(assignment, profile.Availability);
                db.Set<AuditLog>().Add(AuditLog.ForUserAction(
                    order.TenantId,
                    order.FarmId,
                    actorId,
                    ResolveCorrelationId(),
                    nameof(SurveyOrderManagerAssignment),
                    assignment.Id,
                    "MANAGER_CHECKOUT_ORDER",
                    oldData,
                    newData,
                    now));

                await db.SaveChangesAsync(token);
                await PublishOrderNoticeAsync(
                    order.Id,
                    "MANAGER_CHECKED_OUT_AVAILABLE",
                    assignment.Id.ToString("D"),
                    "ADMIN",
                    "Manager đã checkout và sẵn sàng nhận đơn mới",
                    "Manager đã hoàn tất bay/nhập liệu đơn hiện tại và giải phóng trạng thái sang rảnh (Available).",
                    now,
                    token);
                await SignalOrderChangedAsync(order.Id, token);

                return Result.Success(ToView(assignment, order, profile.Availability, isReplay: false));
            },
            cancellationToken);
    }

    private async Task<Result<ManagerOrderAssignmentActionView>> ExecuteInTransactionAsync(
        Func<Guid, Guid, CancellationToken, Task<Result<ManagerOrderAssignmentActionView>>> operation,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized || executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
        }

        if (db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "IManagerOrderAssignmentCoordinator cannot execute inside an outer SQL transaction.");
        }

        var profileId = await db.Set<SystemManagerProfile>()
            .AsNoTracking()
            .Where(p => p.UserId == actorId)
            .Select(p => p.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (profileId == Guid.Empty)
        {
            return Result.Failure<ManagerOrderAssignmentActionView>(Forbidden());
        }

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        try
        {
            var result = await operation(actorId, profileId, cancellationToken);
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
            return Result.Failure<ManagerOrderAssignmentActionView>(
                Conflict("CONCURRENCY_CONFLICT", "The order or manager profile changed concurrently. Reload and retry."));
        }
        catch (PostgresException ex) when (ex.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<ManagerOrderAssignmentActionView>(
                Conflict("CONCURRENCY_CONFLICT", "A concurrent update conflicted with this manager action. Reload and retry."));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState is
            PostgresErrorCodes.UniqueViolation or
            PostgresErrorCodes.SerializationFailure or
            PostgresErrorCodes.DeadlockDetected)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<ManagerOrderAssignmentActionView>(
                Conflict("CONCURRENCY_CONFLICT", "A concurrent update conflicted with this manager action. Reload and retry."));
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task<SystemManagerProfile?> LockProfileAsync(
        Guid profileId,
        bool forUpdate,
        CancellationToken cancellationToken)
    {
        var sql = forUpdate
            ? db.Set<SystemManagerProfile>().FromSqlInterpolated($"""
                SELECT p.* FROM identity.system_manager_profiles p
                JOIN identity.users u ON u.id = p.user_id
                WHERE p.id = {profileId} AND u.status = 'ACTIVE' AND u.deleted_at IS NULL
                FOR UPDATE OF p
                """)
            : db.Set<SystemManagerProfile>().FromSqlInterpolated($"""
                SELECT p.* FROM identity.system_manager_profiles p
                JOIN identity.users u ON u.id = p.user_id
                WHERE p.id = {profileId} AND u.status = 'ACTIVE' AND u.deleted_at IS NULL
                FOR SHARE OF p
                """);

        return await sql.SingleOrDefaultAsync(cancellationToken);
    }

    private Task<SurveyOrder?> LockOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>()
            .FromSqlInterpolated($"""
                SELECT o.*, o.xmin FROM survey.survey_orders o
                WHERE o.id = {orderId}
                FOR UPDATE OF o
                """)
            .SingleOrDefaultAsync(cancellationToken);

    private Task<SurveyOrderManagerAssignment?> LockActiveAssignmentAsync(
        Guid orderId,
        CancellationToken cancellationToken) =>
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

    private Guid ResolveCorrelationId() =>
        executionContext.CorrelationId != Guid.Empty
            ? executionContext.CorrelationId
            : Guid.CreateVersion7();

    private static string? NormalizeOptionalNote(string? note) =>
        string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static JsonDocument Snapshot(
        SurveyOrderManagerAssignment assignment,
        SystemManagerAvailabilityStatus availability) =>
        JsonSerializer.SerializeToDocument(new
        {
            assignment.Id,
            assignment.SurveyOrderId,
            assignment.SystemManagerProfileId,
            Status = assignment.Status.ToString(),
            ManagerAvailability = availability.ToString(),
            assignment.AcceptedAt,
            assignment.RejectedAt,
            assignment.CheckedOutAt,
            assignment.ReleasedAt
        });

    private static ManagerOrderAssignmentActionView ToView(
        SurveyOrderManagerAssignment assignment,
        SurveyOrder order,
        SystemManagerAvailabilityStatus availability,
        bool isReplay) =>
        new(
            assignment.Id,
            assignment.SurveyOrderId,
            order.Version,
            order.Status.ToString(),
            assignment.SystemManagerProfileId,
            assignment.Status.ToString(),
            availability.ToString(),
            assignment.AcceptedAt,
            assignment.RejectedAt,
            assignment.CheckedOutAt,
            assignment.UpdatedAt,
            isReplay);

    private static AppError Forbidden() =>
        AppError.Forbidden("ManagerOrderAssignment.Forbidden", "Actor is not authorized for this manager order assignment.");

    private static AppError NotFound() =>
        AppError.NotFound("ManagerOrderAssignment.NotFound", "Survey order was not found.");

    private static AppError InvalidInput(string message) =>
        AppError.Validation("ManagerOrderAssignment.InvalidInput", message);

    private static AppError Conflict(string code, string message) =>
        AppError.Conflict(code, message);
}
