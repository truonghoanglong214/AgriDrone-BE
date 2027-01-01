using System.Globalization;
using System.Text.Json;
using AgriDrone.Database.Notifications;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Messaging.Outbox;
using AgriDrone.SharedInfrastructure.Messaging.Persistence;
using AgriDrone.SharedInfrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Database.Surveys;

internal sealed class V3OrderLifecycleActions(
    AgriDroneSchemaDbContext db,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    OutboxMessageFactory? outboxFactory = null)
    : IV3OrderLifecycleActions
{
    public async Task<Result<V3CancellationRequestView>> RequestCancellationAsync(
        Guid orderId, uint expectedVersion, Guid operationId, string reasonCode, string? reasonDescription,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId || executionContext.TenantId is not Guid tenantId)
            return Result.Failure<V3CancellationRequestView>(Forbidden());

        reasonCode = reasonCode.Trim();
        reasonDescription = string.IsNullOrWhiteSpace(reasonDescription) ? null : reasonDescription.Trim();
        if (operationId == Guid.Empty || reasonCode.Length is < 1 or > 64 || reasonDescription?.Length > 500)
            return Result.Failure<V3CancellationRequestView>(InvalidInput());

        return await InTransactionAsync(async token =>
        {
            var owner = await db.Database.SqlQuery<Guid>($"""
                SELECT tm.user_id AS "Value"
                FROM identity.tenant_memberships tm
                JOIN identity.tenants t ON t.id = tm.tenant_id
                JOIN identity.users u ON u.id = tm.user_id
                WHERE tm.tenant_id = {tenantId} AND tm.user_id = {actorId}
                    AND tm.role = 'OWNER' AND tm.status = 'ACTIVE'
                    AND t.status = 'ACTIVE' AND t.deleted_at IS NULL
                    AND u.status = 'ACTIVE' AND u.deleted_at IS NULL
                FOR SHARE OF tm, t, u
                """).ToListAsync(token);
            if (owner.Count == 0)
                return Result.Failure<V3CancellationRequestView>(Forbidden());

            var order = await LockOrderAsync(orderId, tenantId, token);
            if (order is null)
                return Result.Failure<V3CancellationRequestView>(NotFound());

            var existing = await ReadCancellationRequestAsync(orderId, token);
            if (existing is not null)
            {
                return existing.RequestId == operationId && existing.ReasonCode == reasonCode &&
                    existing.ReasonDescription == reasonDescription
                    ? Result.Success(existing)
                    : Result.Failure<V3CancellationRequestView>(Conflict("A cancellation request already exists for this order."));
            }

            if (order.Version != expectedVersion || order.Status is SurveyOrderStatus.Cancelled or SurveyOrderStatus.Completed)
                return Result.Failure<V3CancellationRequestView>(Conflict("The order has changed or cannot be cancelled."));

            var now = timeProvider.GetUtcNow();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO survey.v3_cancellation_requests
                    (order_id, request_id, requested_by, reason_code, reason_description, created_at)
                VALUES ({orderId}, {operationId}, {actorId}, {reasonCode}, {reasonDescription}, {now})
                """, token);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                SELECT notification.publish_order_notice({orderId}, 'SURVEY_CANCELLATION_DECISION_REQUIRED',
                    {orderId.ToString("D")}, ARRAY['ADMIN'], 'Đơn khảo sát cần quyết định hủy',
                    'Owner đã gửi yêu cầu hủy đơn.', {now})
                """, token);
            return Result.Success(new V3CancellationRequestView(orderId, operationId, actorId, reasonCode, reasonDescription, now));
        }, cancellationToken);
    }

    public async Task<Result<V3CancellationRequestView>> GetCancellationRequestAsync(
        Guid orderId, CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId || !await IsActiveAdminAsync(actorId, cancellationToken))
            return Result.Failure<V3CancellationRequestView>(Forbidden());

        var request = await ReadCancellationRequestAsync(orderId, cancellationToken);
        return request is not null
            ? Result.Success(request)
            : Result.Failure<V3CancellationRequestView>(NotFound());
    }

    public Task<Result<V3OrderManagerChangeView>> AssignManagerAsync(
        Guid orderId, uint expectedVersion, Guid operationId, Guid managerProfileId, string reason,
        CancellationToken cancellationToken) =>
        AssignManagerAsync(orderId, expectedVersion, operationId, managerProfileId, reason, null, cancellationToken);

    public async Task<Result<V3OrderManagerChangeView>> AssignManagerAsync(
        Guid orderId, uint expectedVersion, Guid operationId, Guid managerProfileId, string reason,
        int? flightDeadlineDays, CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
            return Result.Failure<V3OrderManagerChangeView>(Forbidden());

        reason = reason.Trim();
        if (operationId == Guid.Empty || managerProfileId == Guid.Empty || reason.Length is < 1 or > 500)
            return Result.Failure<V3OrderManagerChangeView>(InvalidInput());

        return await InTransactionAsync(async token =>
        {
            if (!await IsActiveAdminAsync(actorId, token))
                return Result.Failure<V3OrderManagerChangeView>(Forbidden());

            // ADR 0020 Rank 0: Lock active ManagerFlightDeadlinePolicy before Rank 1/2 locks
            var deadlinePolicy = await db.Set<ManagerFlightDeadlinePolicy>()
                .FromSqlInterpolated($"""
                    SELECT p.* FROM survey.manager_flight_deadline_policies p
                    WHERE p.effective_to IS NULL
                    ORDER BY p.version_number DESC
                    LIMIT 1
                    FOR SHARE OF p
                    """)
                .SingleOrDefaultAsync(token);
            if (deadlinePolicy is null)
            {
                return Result.Failure<V3OrderManagerChangeView>(
                    ManagerFlightDeadlineErrors.PolicyNotConfigured());
            }

            int resolvedDeadlineDays;
            try
            {
                resolvedDeadlineDays = deadlinePolicy.ResolveDays(flightDeadlineDays);
            }
            catch (SurveyDomainException ex)
            {
                return Result.Failure<V3OrderManagerChangeView>(
                    AppError.Validation(ex.Code, ex.Message));
            }

            var discoveredOldProfileId = await db.Set<SurveyOrderManagerAssignment>()
                .AsNoTracking()
                .Where(a => a.SurveyOrderId == orderId &&
                            (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                             a.Status == SurveyOrderManagerAssignmentStatus.Accepted))
                .Select(a => (Guid?)a.SystemManagerProfileId)
                .SingleOrDefaultAsync(token);

            var lockProfileIds = discoveredOldProfileId is Guid oldId && oldId != managerProfileId
                ? new[] { oldId, managerProfileId }.OrderBy(id => id).ToArray()
                : [managerProfileId];

            // ADR 0020 Rank 1: Lock involved SystemManagerProfiles in deterministic ID order BEFORE Order Rank 2
            var lockedProfiles = await db.Set<SystemManagerProfile>()
                .FromSqlInterpolated($"""
                    SELECT p.* FROM identity.system_manager_profiles p
                    WHERE p.id = ANY({lockProfileIds})
                    ORDER BY p.id
                    FOR UPDATE OF p
                    """)
                .ToListAsync(token);

            var manager = await db.Database.SqlQuery<Guid>($"""
                SELECT u.id AS "Value"
                FROM identity.system_manager_profiles p
                JOIN identity.users u ON u.id = p.user_id
                JOIN identity.user_roles ur ON ur.user_id = u.id
                JOIN identity.roles r ON r.id = ur.role_id
                WHERE p.id = {managerProfileId} AND p.status = 'ACTIVE'
                  AND u.status = 'ACTIVE' AND u.deleted_at IS NULL AND r.code = 'SYSTEM_MANAGER'
                FOR SHARE OF u, ur
                """).ToListAsync(token);

            var order = await LockOrderAsync(orderId, null, token);
            if (order is null)
                return Result.Failure<V3OrderManagerChangeView>(NotFound());

            var existing = await db.Database.SqlQuery<ManagerChangeRow>($"""
                SELECT manager_profile_id AS "ManagerProfileId", order_version AS "OrderVersion", reason AS "Reason"
                FROM survey.v3_order_manager_changes WHERE order_id = {orderId} AND operation_id = {operationId}
                """).SingleOrDefaultAsync(token);
            if (existing is not null)
            {
                return existing.ManagerProfileId == managerProfileId && existing.Reason == reason
                    ? Result.Success(new V3OrderManagerChangeView(orderId, operationId, managerProfileId, (uint)existing.OrderVersion))
                    : Result.Failure<V3OrderManagerChangeView>(Conflict("The operation ID was already used for another assignment."));
            }

            if (manager.Count == 0)
                return Result.Failure<V3OrderManagerChangeView>(Conflict("The Manager must be active."));

            if (order.Version != expectedVersion || order.Status is SurveyOrderStatus.Capturing or
                SurveyOrderStatus.Cancelled or SurveyOrderStatus.Completed)
            {
                return Result.Failure<V3OrderManagerChangeView>(Conflict("The order has changed or cannot be reassigned in its current state."));
            }

            var activeAssignment = await db.Set<SurveyOrderManagerAssignment>()
                .FromSqlInterpolated($"""
                    SELECT a.* FROM survey.survey_order_manager_assignments a
                    WHERE a.survey_order_id = {orderId}
                      AND a.status IN ('ASSIGNED'::system.survey_order_manager_assignment_status, 'ACCEPTED'::system.survey_order_manager_assignment_status)
                    FOR UPDATE OF a
                    """)
                .SingleOrDefaultAsync(token);

            if (activeAssignment?.SystemManagerProfileId != discoveredOldProfileId)
            {
                return Result.Failure<V3OrderManagerChangeView>(Conflict("Concurrent manager assignment change detected. Reload and retry."));
            }

            var now = timeProvider.GetUtcNow();
            var changed = order.AssignedSystemManagerProfileId != managerProfileId;
            var needsOrderAssignment = activeAssignment is null || activeAssignment.SystemManagerProfileId != managerProfileId;
            if (!changed && !needsOrderAssignment &&
                flightDeadlineDays.HasValue &&
                activeAssignment?.FlightDeadlineDays != resolvedDeadlineDays)
            {
                return Result.Failure<V3OrderManagerChangeView>(
                    AppError.Conflict(
                        "MANAGER_FLIGHT_DEADLINE_CHANGE_REQUIRES_EXTENSION",
                        "Manager hiện đang giữ đơn này; không thể thay đổi hạn bay trực tiếp qua API gán Manager. Vui lòng sử dụng luồng duyệt gia hạn (ExtensionRequest)."));
            }

            Guid? previousRecipient = null;
            DateTimeOffset? resultDeadlineAt = activeAssignment?.CurrentFlightDeadlineAt;
            int? resultDeadlineDays = activeAssignment?.FlightDeadlineDays;
            if (changed || needsOrderAssignment)
            {
                var newProfile = lockedProfiles.SingleOrDefault(p => p.Id == managerProfileId);
                var hasOtherActiveOrder = await db.Set<SurveyOrderManagerAssignment>()
                    .AsNoTracking()
                    .AnyAsync(a => a.SystemManagerProfileId == managerProfileId &&
                                   a.SurveyOrderId != orderId &&
                                   (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                                    a.Status == SurveyOrderManagerAssignmentStatus.Accepted),
                        token);

                var keepingSameManager = activeAssignment?.SystemManagerProfileId == managerProfileId;
                if (newProfile is null ||
                    newProfile.Status != SystemManagerProfileStatus.Active ||
                    (!keepingSameManager && !newProfile.CanBeAssigned(now)) ||
                    hasOtherActiveOrder)
                {
                    return Result.Failure<V3OrderManagerChangeView>(
                        AppError.Conflict("MANAGER_NOT_AVAILABLE_FOR_ASSIGNMENT", "Manager được chọn đang bận hoặc không sẵn sàng nhận đơn."));
                }

                if (changed)
                {
                    previousRecipient = await db.Database.SqlQuery<Guid?>($"""
                        SELECT notification.survey_order_manager_id({order.AssignedSystemManagerProfileId}::uuid,
                            {order.TenantId}, {order.FarmId}) AS "Value"
                        """).SingleAsync(token);
                }

                if (activeAssignment is not null)
                {
                    activeAssignment.MarkReassigned(reason, now);
                    var oldProfile = lockedProfiles.SingleOrDefault(p => p.Id == activeAssignment.SystemManagerProfileId);
                    oldProfile?.ReleaseBusyToAvailable(now);
                    await db.SaveChangesAsync(token);
                }

                var newAssignment = SurveyOrderManagerAssignment.CreateAssigned(
                    Guid.CreateVersion7(),
                    order.Id,
                    order.TenantId,
                    order.FarmId,
                    managerProfileId,
                    actorId,
                    operationId,
                    reason,
                    now,
                    deadlinePolicy.Id,
                    resolvedDeadlineDays,
                    deadlinePolicy.TimeZoneId);
                var confirmedStart = activeAssignment?.FlightDeadlineStartAt ??
                    await db.Set<SurveyAppointment>()
                        .Where(a => a.SurveyOrderId == order.Id &&
                            a.Purpose == SurveyAppointmentPurpose.Capture &&
                            a.Status == SurveyAppointmentStatus.Confirmed &&
                            a.ConfirmedByTenantOwnerId != null)
                        .Select(a => (DateTimeOffset?)a.ProposedStartAt)
                        .SingleOrDefaultAsync(token);
                if (confirmedStart.HasValue)
                {
                    newAssignment.ScheduleFlightDeadline(confirmedStart.Value, now);
                }
                db.Set<SurveyOrderManagerAssignment>().Add(newAssignment);
                if (newProfile.Availability == SystemManagerAvailabilityStatus.Available)
                {
                    newProfile.MarkBusy(now);
                }

                order.AssignManager(managerProfileId, newAssignment.Id);
                resultDeadlineAt = newAssignment.CurrentFlightDeadlineAt;
                resultDeadlineDays = newAssignment.FlightDeadlineDays;
                await db.SaveChangesAsync(token);
            }

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO survey.v3_order_manager_changes
                    (order_id, operation_id, manager_profile_id, changed_by, order_version, reason, changed_at)
                VALUES ({orderId}, {operationId}, {managerProfileId}, {actorId}, {(long)order.Version}, {reason}, {now})
                """, token);

            if (changed && previousRecipient != manager[0])
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    SELECT notification.publish_order_notice({orderId}, 'SURVEY_ORDER_ASSIGNED',
                        {orderId.ToString("D") + ":" + operationId.ToString("D")}, ARRAY['MANAGER'],
                        'Bạn được giao đơn khảo sát', 'Mở đơn để xem việc cần xử lý.', {now})
                    """, token);
            }

            return Result.Success(new V3OrderManagerChangeView(
                orderId,
                operationId,
                managerProfileId,
                order.Version,
                resultDeadlineAt,
                resultDeadlineDays));
        }, cancellationToken);
    }

    public async Task<Result<IReadOnlyList<V3CancellationRefundView>>> GetCancellationRefundsAsync(
        Guid orderId, CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId || !await IsActiveAdminAsync(actorId, cancellationToken))
            return Result.Failure<IReadOnlyList<V3CancellationRefundView>>(Forbidden());

        var order = await db.Set<SurveyOrder>().AsNoTracking()
            .Where(item => item.Id == orderId && item.Scope == ContractScope.V3)
            .Select(item => new { item.TenantId }).SingleOrDefaultAsync(cancellationToken);
        if (order is null)
            return Result.Failure<IReadOnlyList<V3CancellationRefundView>>(NotFound());

        var refunds = await db.Set<SurveyRefundObligation>().AsNoTracking()
            .Where(item => item.SurveyOrderId == orderId && item.TenantId == order.TenantId &&
                (item.OriginKind == SurveyRefundOriginKind.CancellationReturn || item.OriginKind == SurveyRefundOriginKind.ServiceFailure))
            .OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id)
            .Select(item => new V3CancellationRefundView(item.Id, item.Amount, item.Currency, item.Status, item.CompletedAt))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<V3CancellationRefundView>>(refunds);
    }

    public async Task<Result<V3CancellationRefundTransferView>> RecordCancellationRefundTransferAsync(
        Guid orderId, Guid obligationId, Guid operationId, string transferReference, decimal amount,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
            return Result.Failure<V3CancellationRefundTransferView>(Forbidden());

        transferReference = transferReference.Trim();
        if (operationId == Guid.Empty || transferReference.Length is < 1 or > 150 || amount <= 0m || amount != decimal.Truncate(amount))
            return Result.Failure<V3CancellationRefundTransferView>(InvalidInput());

        return await InTransactionAsync(async token =>
        {
            if (!await IsActiveAdminAsync(actorId, token))
                return Result.Failure<V3CancellationRefundTransferView>(Forbidden());

            var order = await LockOrderAsync(orderId, null, token);
            if (order is null)
                return Result.Failure<V3CancellationRefundTransferView>(NotFound());

            var obligation = await db.Set<SurveyRefundObligation>().FromSqlInterpolated($"""
                SELECT * FROM survey.survey_refund_obligations
                WHERE id = {obligationId} AND survey_order_id = {orderId} AND tenant_id = {order.TenantId} FOR UPDATE
                """).AsTracking().SingleOrDefaultAsync(token);
            if (obligation is null || obligation.OriginKind is not
                (SurveyRefundOriginKind.CancellationReturn or SurveyRefundOriginKind.ServiceFailure))
            {
                return Result.Failure<V3CancellationRefundTransferView>(NotFound());
            }

            var existing = await db.Database.SqlQuery<RefundTransferRow>($"""
                SELECT operation_id AS "OperationId", amount AS "Amount", transfer_reference AS "TransferReference",
                    recorded_at AS "RecordedAt"
                FROM survey.v3_cancellation_refund_transfers WHERE refund_obligation_id = {obligationId}
                """).SingleOrDefaultAsync(token);
            if (existing is not null)
            {
                return existing.OperationId == operationId && existing.Amount == amount &&
                    string.Equals(existing.TransferReference, transferReference, StringComparison.OrdinalIgnoreCase)
                    ? Result.Success(new V3CancellationRefundTransferView(obligationId, operationId, existing.Amount, existing.RecordedAt))
                    : Result.Failure<V3CancellationRefundTransferView>(Conflict("A transfer was already recorded for this refund."));
            }

            if (order.Status != SurveyOrderStatus.Cancelled || amount != obligation.Amount ||
                obligation.Status is SurveyRefundObligationStatus.Completed or SurveyRefundObligationStatus.Cancelled)
            {
                return Result.Failure<V3CancellationRefundTransferView>(Conflict("The transfer does not match a pending refund for a cancelled order."));
            }

            var now = timeProvider.GetUtcNow();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO survey.v3_cancellation_refund_transfers
                    (refund_obligation_id, operation_id, recorded_by, transfer_reference, amount, recorded_at)
                VALUES ({obligationId}, {operationId}, {actorId}, {transferReference}, {amount}, {now})
                """, token);
            if (obligation.Status == SurveyRefundObligationStatus.Pending)
                obligation.MarkReserved(now);
            if (obligation.Status == SurveyRefundObligationStatus.Reserved)
                obligation.MarkExecuting(now);
            obligation.MarkCompleted(now);

            using var audit = JsonSerializer.SerializeToDocument(new { orderId, obligationId, operationId, amount });
            db.Set<AuditLog>().Add(AuditLog.ForSystemAdminAction(
                actorId, executionContext.CorrelationId, nameof(SurveyRefundObligation), obligationId,
                "RECORD_CANCELLATION_REFUND_TRANSFER", null, audit, now));

            if (outboxFactory is not null)
            {
                var recipient = await SurveyCustomerEmailRecipientLookup.ResolveForOrderAsync(
                    db, order.Id, token);
                if (recipient is not null)
                {
                    var notificationId = Guid.CreateVersion7();
                    var correlationId = executionContext.CorrelationId != Guid.Empty
                        ? executionContext.CorrelationId
                        : Guid.CreateVersion7();
                    var emailPayload = new EmailNotificationRequestedV1(
                        NotificationId: notificationId,
                        TemplateKey: EmailTemplateKeys.SurveyCancellationRefunded,
                        Recipients: [new EmailRecipientV1(recipient.Email, recipient.DisplayName)],
                        Variables: new Dictionary<string, string>
                        {
                            [EmailTemplateVariableKeys.ApplicantName] = recipient.DisplayName,
                            [EmailTemplateVariableKeys.OrderNumber] = recipient.OrderNumber,
                            [EmailTemplateVariableKeys.FarmName] = recipient.FarmName,
                            [EmailTemplateVariableKeys.SurveyServiceName] = recipient.ServiceName,
                            [EmailTemplateVariableKeys.RefundAmount] = amount.ToString(CultureInfo.InvariantCulture),
                            [EmailTemplateVariableKeys.TransferReference] = transferReference,
                            [EmailTemplateVariableKeys.OccurredAt] = now.ToString("O")
                        });
                    var envelope = IntegrationEventEnvelopeFactory.Create(
                        IntegrationEventDescriptors.EmailNotificationRequestedV1,
                        notificationId,
                        correlationId,
                        order.TenantId,
                        actorId != Guid.Empty ? actorId : null,
                        now,
                        emailPayload);
                    db.Set<OutboxMessage>().Add(outboxFactory.Create(
                        envelope,
                        IntegrationEventTypes.EmailNotificationRequestedV1,
                        order.Id.ToString("D")));
                }
            }

            await db.SaveChangesAsync(token);
            return Result.Success(new V3CancellationRefundTransferView(obligationId, operationId, amount, now));
        }, cancellationToken);
    }

    private Task<bool> IsActiveAdminAsync(Guid actorId, CancellationToken cancellationToken) =>
        WebNotificationRecipients.ActiveUsersWithRole(db, SystemRoleCodes.SystemAdmin)
            .AnyAsync(id => id == actorId, cancellationToken);

    private Task<SurveyOrder?> LockOrderAsync(Guid orderId, Guid? tenantId, CancellationToken cancellationToken) =>
        db.Set<SurveyOrder>().FromSqlInterpolated($"""
            SELECT o.*, o.xmin FROM survey.survey_orders o
            WHERE o.id = {orderId} AND o.scope = 'V3' AND ({tenantId}::uuid IS NULL OR o.tenant_id = {tenantId}::uuid)
            FOR UPDATE
            """).AsTracking().SingleOrDefaultAsync(cancellationToken);

    private Task<V3CancellationRequestView?> ReadCancellationRequestAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<V3CancellationRequestView>($"""
            SELECT order_id AS "OrderId", request_id AS "RequestId", requested_by AS "RequestedByUserId", reason_code AS "ReasonCode",
                reason_description AS "ReasonDescription", created_at AS "CreatedAt"
            FROM survey.v3_cancellation_requests WHERE order_id = {orderId}
            """).SingleOrDefaultAsync(cancellationToken);

    private async Task<Result<T>> InTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> operation, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var result = await operation(cancellationToken);
            if (result.IsSuccess)
                await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (PostgresException exception) when (IsConcurrentChange(exception.SqlState))
        {
            return Result.Failure<T>(Conflict("The operation conflicts with an existing record or a concurrent change."));
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException ||
            exception.HasPostgresSqlState(PostgresErrorCodes.UniqueViolation) ||
            exception.HasPostgresSqlState(PostgresErrorCodes.SerializationFailure) ||
            exception.HasPostgresSqlState(PostgresErrorCodes.DeadlockDetected))
        {
            return Result.Failure<T>(Conflict("The operation conflicts with an existing record or a concurrent change."));
        }
    }

    private static bool IsConcurrentChange(string code) =>
        code is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected;
    private static AppError Forbidden() => AppError.Forbidden("SurveyLifecycle.Forbidden", "The actor cannot perform this operation.");
    private static AppError NotFound() => AppError.NotFound("SurveyLifecycle.NotFound", "The survey order or record was not found.");
    private static AppError InvalidInput() => AppError.Validation("SurveyLifecycle.InvalidInput", "The operation payload is invalid.");
    private static AppError Conflict(string message) => AppError.Conflict("SurveyLifecycle.Conflict", message);

    private sealed record ManagerChangeRow(Guid ManagerProfileId, long OrderVersion, string Reason);
    private sealed record RefundTransferRow(Guid OperationId, decimal Amount, string TransferReference, DateTimeOffset RecordedAt);
}
