using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SystemManagerScheduleQueries(
    AgriDroneSchemaDbContext context,
    IExecutionContext executionContext,
    TimeProvider? timeProvider = null) : ISystemManagerScheduleQueries
{
    private const int MaximumPageSize = 100;

    public async Task<Result<PagedResult<ManagerAvailabilityBoardItem>>> GetManagerAvailabilityBoardAsync(
        ManagerAvailabilityBoardFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        EnsureValidPage(page);

        if (!TryGetActor(out var actorId) || !await IsActiveAdminAsync(actorId, cancellationToken))
        {
            return Result.Failure<PagedResult<ManagerAvailabilityBoardItem>>(Forbidden());
        }

        var profilesQuery =
            from profile in context.Set<SystemManagerProfile>().AsNoTracking()
            join user in context.Set<User>().AsNoTracking() on profile.UserId equals user.Id
            where user.DeletedAt == null && user.Status == UserStatus.Active
            select new { profile, user };

        if (!string.IsNullOrWhiteSpace(filter.Availability))
        {
            if (!Enum.TryParse<SystemManagerAvailabilityStatus>(filter.Availability.Trim(), ignoreCase: true, out var availabilityFilter))
            {
                return Result.Failure<PagedResult<ManagerAvailabilityBoardItem>>(
                    AppError.Validation("ManagerSchedule.InvalidAvailability", $"Invalid availability filter '{filter.Availability}'."));
            }

            profilesQuery = profilesQuery.Where(x => x.profile.Availability == availabilityFilter);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = EscapeLikePattern(filter.Search.Trim());
            var pattern = $"%{term}%";
            profilesQuery = profilesQuery.Where(x =>
                EF.Functions.ILike(x.user.FullName, pattern, "\\") ||
                EF.Functions.ILike(x.user.Email, pattern, "\\") ||
                (x.user.Phone != null && EF.Functions.ILike(x.user.Phone, pattern, "\\")));
        }

        var profiles = await profilesQuery
            .OrderBy(x => x.user.FullName)
            .ThenBy(x => x.profile.Id)
            .Select(x => new ManagerProfileRow(
                x.profile.Id,
                x.profile.UserId,
                x.user.FullName,
                x.user.Email,
                x.user.Phone,
                x.profile.Status,
                x.profile.Availability))
            .ToListAsync(cancellationToken);

        var boardItems = await BuildBoardItemsAsync(profiles, cancellationToken);

        IEnumerable<ManagerAvailabilityBoardItem> filtered = boardItems;
        if (filter.OnlyAssignable.HasValue)
        {
            filtered = filtered.Where(x => x.CanBeAssignedNewOrder == filter.OnlyAssignable.Value);
        }

        if (filter.HasOverdueDeadline.HasValue)
        {
            filtered = filtered.Where(x =>
                (x.ActiveAssignment?.IsOverdue ?? false) == filter.HasOverdueDeadline.Value);
        }

        var ordered = filtered
            .OrderByDescending(x => x.CanBeAssignedNewOrder)
            .ThenBy(x => x.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ManagerProfileId)
            .ToList();

        var totalCount = ordered.Count;
        var paged = ordered
            .Skip((page.PageNumber - 1) * page.PageSize)
            .Take(page.PageSize)
            .ToArray();

        return Result.Success(new PagedResult<ManagerAvailabilityBoardItem>(
            paged,
            page.PageNumber,
            page.PageSize,
            totalCount));
    }

    public async Task<Result<ManagerScheduleDetail>> GetManagerScheduleDetailAsync(
        Guid managerProfileId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId) || !await IsActiveAdminAsync(actorId, cancellationToken))
        {
            return Result.Failure<ManagerScheduleDetail>(Forbidden());
        }

        var profile = await (
            from p in context.Set<SystemManagerProfile>().AsNoTracking()
            join u in context.Set<User>().AsNoTracking() on p.UserId equals u.Id
            where p.Id == managerProfileId && u.DeletedAt == null
            select new ManagerProfileRow(
                p.Id,
                p.UserId,
                u.FullName,
                u.Email,
                u.Phone,
                p.Status,
                p.Availability))
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return Result.Failure<ManagerScheduleDetail>(
                AppError.NotFound("ManagerProfile.NotFound", "Không tìm thấy hồ sơ Manager."));
        }

        var summary = (await BuildBoardItemsAsync([profile], cancellationToken)).Single();
        var overruns = await LoadAssignmentOverrunsAsync(summary.ActiveAssignment?.AssignmentId, cancellationToken);
        var history = await LoadRecentHistoricalAssignmentsAsync(profile.ManagerProfileId, cancellationToken);

        return Result.Success(new ManagerScheduleDetail(summary, overruns, history));
    }

    public async Task<Result<MyManagerScheduleView>> GetMyScheduleAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetActor(out var actorId))
        {
            return Result.Failure<MyManagerScheduleView>(Forbidden());
        }

        var profile = await (
            from p in context.Set<SystemManagerProfile>().AsNoTracking()
            join u in context.Set<User>().AsNoTracking() on p.UserId equals u.Id
            where p.UserId == actorId && u.DeletedAt == null && u.Status == UserStatus.Active
            select new ManagerProfileRow(
                p.Id,
                p.UserId,
                u.FullName,
                u.Email,
                u.Phone,
                p.Status,
                p.Availability))
            .SingleOrDefaultAsync(cancellationToken);

        if (profile is null)
        {
            return Result.Failure<MyManagerScheduleView>(Forbidden());
        }

        var summary = (await BuildBoardItemsAsync([profile], cancellationToken)).Single();
        var overruns = await LoadAssignmentOverrunsAsync(summary.ActiveAssignment?.AssignmentId, cancellationToken);
        var history = await LoadRecentHistoricalAssignmentsAsync(profile.ManagerProfileId, cancellationToken);

        return Result.Success(new MyManagerScheduleView(
            summary.ManagerProfileId,
            summary.ProfileStatus,
            summary.Availability,
            summary.ActiveAssignment,
            summary.UpcomingAppointments,
            overruns,
            history));
    }

    private async Task<List<ManagerAvailabilityBoardItem>> BuildBoardItemsAsync(
        IReadOnlyList<ManagerProfileRow> profiles,
        CancellationToken cancellationToken)
    {
        if (profiles.Count == 0)
        {
            return [];
        }

        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var profileIds = profiles.Select(x => x.ManagerProfileId).ToArray();

        var activeAssignments = await (
            from a in context.Set<SurveyOrderManagerAssignment>().AsNoTracking()
            join o in context.Set<SurveyOrder>().AsNoTracking() on a.SurveyOrderId equals o.Id
            join t in context.Set<Tenant>().AsNoTracking() on o.TenantId equals t.Id
            join f in context.Set<Farm>().AsNoTracking() on new { o.TenantId, o.FarmId } equals new { f.TenantId, FarmId = f.Id }
            join s in context.Set<SurveyService>().AsNoTracking() on o.SurveyServiceId equals s.Id
            where profileIds.Contains(a.SystemManagerProfileId) &&
                  (a.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                   a.Status == SurveyOrderManagerAssignmentStatus.Accepted)
            select new ActiveAssignmentRow(
                a.Id,
                a.SystemManagerProfileId,
                a.SurveyOrderId,
                o.OrderNumber,
                t.Name,
                f.Name,
                s.Code,
                o.Status,
                a.Status,
                a.AssignedAt,
                a.AcceptedAt,
                a.FlightDeadlineDays,
                a.InitialFlightDeadlineAt,
                a.CurrentFlightDeadlineAt,
                a.DeadlineLocalDate,
                a.DeadlineTimeZoneId,
                a.FlightDeadlineStartAt))
            .ToListAsync(cancellationToken);

        var activeByProfile = activeAssignments
            .GroupBy(x => x.SystemManagerProfileId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.AssignedAt).First());

        var orderIds = activeAssignments.Select(x => x.OrderId).Distinct().ToArray();
        var assignmentIds = activeAssignments.Select(x => x.AssignmentId).Distinct().ToArray();

        var appointmentsByOrder = orderIds.Length == 0
            ? new Dictionary<Guid, List<ManagerScheduledFlightSlot>>()
            : (await (
                from ap in context.Set<SurveyAppointment>().AsNoTracking()
                join o in context.Set<SurveyOrder>().AsNoTracking() on ap.SurveyOrderId equals o.Id
                where orderIds.Contains(ap.SurveyOrderId) &&
                      (ap.Status == SurveyAppointmentStatus.Proposed ||
                       ap.Status == SurveyAppointmentStatus.Confirmed ||
                       ap.Status == SurveyAppointmentStatus.RescheduleRequested)
                orderby ap.ProposedStartAt
                select new ManagerScheduledFlightSlot(
                    ap.Id,
                    ap.SurveyOrderId,
                    o.OrderNumber,
                    ap.Purpose,
                    ap.Status,
                    ap.ProposedStartAt,
                    ap.ProposedEndAt))
                .ToListAsync(cancellationToken))
                .GroupBy(x => x.OrderId)
                .ToDictionary(g => g.Key, g => g.ToList());

        var attemptsByOrder = orderIds.Length == 0
            ? new Dictionary<Guid, List<CaptureAttemptStatus>>()
            : (await context.Set<CaptureAttempt>()
                .AsNoTracking()
                .Where(ca => orderIds.Contains(ca.OrderId))
                .Select(ca => new { ca.OrderId, ca.Status })
                .ToListAsync(cancellationToken))
                .GroupBy(x => x.OrderId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Status).ToList());

        var inFlightMissionOrders = orderIds.Length == 0
            ? new HashSet<Guid>()
            : (await context.Set<DroneMission>()
                .AsNoTracking()
                .Where(dm => dm.SurveyOrderId.HasValue &&
                             orderIds.Contains(dm.SurveyOrderId.Value) &&
                             dm.Status == MissionStatus.InFlight)
                .Select(dm => dm.SurveyOrderId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken))
                .ToHashSet();

        var overrunsByAssignment = assignmentIds.Length == 0
            ? new Dictionary<Guid, List<OverrunSummaryRow>>()
            : (await context.Set<ManagerFlightDeadlineOverrun>()
                .AsNoTracking()
                .Where(o => assignmentIds.Contains(o.AssignmentId))
                .Select(o => new OverrunSummaryRow(
                    o.AssignmentId,
                    o.Kind,
                    o.DeadlineAtSubmissionUtc,
                    o.ReviewStatus,
                    o.EvidenceReference))
                .ToListAsync(cancellationToken))
                .GroupBy(x => x.AssignmentId)
                .ToDictionary(g => g.Key, g => g.ToList());

        var results = new List<ManagerAvailabilityBoardItem>(profiles.Count);
        foreach (var profile in profiles)
        {
            activeByProfile.TryGetValue(profile.ManagerProfileId, out var active);
            var activeIsOverdue = active?.CurrentFlightDeadlineAt is { } activeDeadline && now > activeDeadline;

            var canBeAssigned = true;
            string? blockReason = null;
            if (profile.ProfileStatus != SystemManagerProfileStatus.Active)
            {
                canBeAssigned = false;
                blockReason = "PROFILE_SUSPENDED";
            }
            else if (active is not null)
            {
                canBeAssigned = false;
                blockReason = activeIsOverdue
                    ? "BUSY_WITH_OVERDUE_ORDER_PENDING_CHECKOUT"
                    : "BUSY_WITH_ACTIVE_ORDER_WITHIN_DEADLINE";
            }
            else if (profile.Availability != SystemManagerAvailabilityStatus.Available)
            {
                canBeAssigned = false;
                blockReason = profile.Availability == SystemManagerAvailabilityStatus.Busy
                    ? "BUSY_WITH_ACTIVE_ORDER_WITHIN_DEADLINE"
                    : "PROFILE_UNAVAILABLE";
            }

            List<ManagerScheduledFlightSlot> slots = active is not null &&
                appointmentsByOrder.TryGetValue(active.OrderId, out var list)
                ? list
                : [];

            ManagerActiveAssignmentScheduleItem? activeItem = null;
            if (active is not null)
            {
                var attemptStatuses = attemptsByOrder.TryGetValue(active.OrderId, out var st) ? st : [];
                var overrunRows = overrunsByAssignment.TryGetValue(active.AssignmentId, out var ov) ? ov : [];

                var isOverdue = activeIsOverdue;
                var overdueMinutes = isOverdue && active.CurrentFlightDeadlineAt is { } dl
                    ? (int)Math.Min(int.MaxValue, Math.Ceiling((now - dl).TotalMinutes))
                    : 0;
                int? daysRemaining = active.FlightDeadlineStartAt <= now &&
                    active.CurrentFlightDeadlineAt is { } dlRem
                    ? (int)Math.Floor((dlRem - now).TotalDays)
                    : null;

                var pendingOverrunCount = overrunRows.Count(x => x.ReviewStatus == ManagerDeadlineOverrunReviewStatus.PendingAdminReview);
                var approvedOverrunCount = overrunRows.Count(x => x.ReviewStatus == ManagerDeadlineOverrunReviewStatus.Approved);
                var hasNonRejectedOverrun = active.CurrentFlightDeadlineAt is { } currentDeadlineForCheck &&
                    overrunRows.Any(x =>
                        x.Kind == ManagerDeadlineOverrunKind.OverrunExplanation &&
                        x.DeadlineAtSubmissionUtc == currentDeadlineForCheck &&
                        x.ReviewStatus != ManagerDeadlineOverrunReviewStatus.Rejected &&
                        !string.IsNullOrWhiteSpace(x.EvidenceReference));

                var (canCheckout, checkoutBlockReason) = EvaluateCheckoutEligibility(
                    active,
                    attemptStatuses,
                    inFlightMissionOrders.Contains(active.OrderId),
                    isOverdue,
                    hasNonRejectedOverrun);

                var nextSlot = slots.Count > 0 ? slots[0] : null;
                activeItem = new ManagerActiveAssignmentScheduleItem(
                    active.AssignmentId,
                    active.OrderId,
                    active.OrderNumber,
                    active.TenantName,
                    active.FarmName,
                    active.ServiceCode,
                    active.OrderStatus,
                    active.AssignmentStatus,
                    active.AssignedAt,
                    active.AcceptedAt,
                    active.FlightDeadlineDays,
                    active.InitialFlightDeadlineAt,
                    active.CurrentFlightDeadlineAt,
                    active.DeadlineLocalDate,
                    active.DeadlineTimeZoneId,
                    daysRemaining,
                    overdueMinutes,
                    isOverdue,
                    pendingOverrunCount,
                    approvedOverrunCount,
                    canCheckout,
                    checkoutBlockReason,
                    nextSlot?.StartAt,
                    nextSlot?.EndAt,
                    nextSlot?.Status,
                    active.FlightDeadlineStartAt,
                    active.AssignmentStatus == SurveyOrderManagerAssignmentStatus.Accepted &&
                    active.CurrentFlightDeadlineAt.HasValue && active.FlightDeadlineStartAt <= now);
            }

            results.Add(new ManagerAvailabilityBoardItem(
                profile.ManagerProfileId,
                profile.UserId,
                profile.FullName,
                profile.Email,
                profile.PhoneNumber,
                profile.ProfileStatus.ToString(),
                profile.Availability.ToString(),
                canBeAssigned,
                blockReason,
                activeItem,
                slots));
        }

        return results;
    }

    private static (bool CanCheckout, string? Reason) EvaluateCheckoutEligibility(
        ActiveAssignmentRow active,
        List<CaptureAttemptStatus> attemptStatuses,
        bool hasInFlightMission,
        bool isOverdue,
        bool hasNonRejectedOverrun)
    {
        if (active.AssignmentStatus != SurveyOrderManagerAssignmentStatus.Accepted)
        {
            return (false, "MANAGER_ACCEPTANCE_REQUIRED");
        }

        var hasInFlightCapture = active.OrderStatus == SurveyOrderStatus.Capturing ||
                                 hasInFlightMission ||
                                 attemptStatuses.Any(s => s == CaptureAttemptStatus.InFlight);
        if (hasInFlightCapture)
        {
            return (false, "CAPTURE_IN_FLIGHT");
        }

        var isOrderInPostFlightOrLater = active.OrderStatus is
            SurveyOrderStatus.AwaitingInputReview or
            SurveyOrderStatus.AwaitingProcessing or
            SurveyOrderStatus.Processing or
            SurveyOrderStatus.AwaitingSettlement or
            SurveyOrderStatus.Completed or
            SurveyOrderStatus.Cancelled;

        var hasUnfinishedAttempt = attemptStatuses.Any(s => s is
            CaptureAttemptStatus.Planned or
            CaptureAttemptStatus.PreflightReady or
            CaptureAttemptStatus.InFlight or
            CaptureAttemptStatus.AwaitingUpload or
            CaptureAttemptStatus.ReflightRequired or
            CaptureAttemptStatus.FlightFailed);

        if (!isOrderInPostFlightOrLater || hasUnfinishedAttempt)
        {
            return (false, "ORDER_NOT_IN_POST_FLIGHT_STAGE");
        }

        if (isOverdue && !hasNonRejectedOverrun)
        {
            return (false, "MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED");
        }

        return (true, null);
    }

    private async Task<IReadOnlyList<ManagerDeadlineOverrunView>> LoadAssignmentOverrunsAsync(
        Guid? assignmentId,
        CancellationToken cancellationToken)
    {
        if (!assignmentId.HasValue)
        {
            return [];
        }

        var rows = await context.Set<ManagerFlightDeadlineOverrun>()
            .AsNoTracking()
            .Where(o => o.AssignmentId == assignmentId.Value)
            .OrderByDescending(o => o.SubmittedAt)
            .ThenByDescending(o => o.Id)
            .ToListAsync(cancellationToken);

        return rows.Select(o => new ManagerDeadlineOverrunView(
            o.Id,
            o.AssignmentId,
            o.SurveyOrderId,
            o.SystemManagerProfileId,
            o.Kind,
            o.ReasonCode,
            o.ReasonDescription,
            o.EvidenceReference,
            o.EvidenceSummary,
            o.OverdueDurationMinutes,
            o.DeadlineAtSubmissionUtc,
            o.RequestedExtensionDays,
            o.OperationId,
            o.SubmittedBy,
            o.SubmittedAt,
            o.ReviewStatus,
            o.ReviewedBy,
            o.ReviewedAt,
            o.ReviewNote,
            o.ApprovedExtensionDays,
            o.NewFlightDeadlineAt,
            IsReplay: false)).ToArray();
    }

    private async Task<IReadOnlyList<ManagerHistoricalAssignmentItem>> LoadRecentHistoricalAssignmentsAsync(
        Guid managerProfileId,
        CancellationToken cancellationToken)
    {
        return await (
            from a in context.Set<SurveyOrderManagerAssignment>().AsNoTracking()
            join o in context.Set<SurveyOrder>().AsNoTracking() on a.SurveyOrderId equals o.Id
            join f in context.Set<Farm>().AsNoTracking() on new { o.TenantId, o.FarmId } equals new { f.TenantId, FarmId = f.Id }
            where a.SystemManagerProfileId == managerProfileId &&
                  a.Status != SurveyOrderManagerAssignmentStatus.Assigned &&
                  a.Status != SurveyOrderManagerAssignmentStatus.Accepted
            orderby a.UpdatedAt descending, a.Id descending
            select new ManagerHistoricalAssignmentItem(
                a.Id,
                a.SurveyOrderId,
                o.OrderNumber,
                f.Name,
                a.Status,
                a.AssignedAt,
                a.AcceptedAt,
                a.CheckedOutAt,
                a.ReleasedAt,
                a.CurrentFlightDeadlineAt,
                a.CurrentFlightDeadlineAt.HasValue &&
                (a.CheckedOutAt ?? a.ReleasedAt ?? a.UpdatedAt) > a.CurrentFlightDeadlineAt.Value))
            .Take(10)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<bool> IsActiveAdminAsync(Guid actorId, CancellationToken cancellationToken) =>
        await context.Database.SqlQuery<int>($"""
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

    private bool TryGetActor(out Guid actorId)
    {
        actorId = executionContext.ActorId ?? Guid.Empty;
        return executionContext.IsInitialized && actorId != Guid.Empty;
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static void EnsureValidPage(PagedRequest page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.PageNumber < 1 || page.PageSize is < 1 or > MaximumPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(page),
                $"Page number must be positive and page size must be between 1 and {MaximumPageSize}.");
        }
    }

    private static AppError Forbidden() =>
        AppError.Forbidden("ManagerSchedule.Forbidden", "Không có quyền truy cập lịch làm việc của Manager.");

    private sealed record ManagerProfileRow(
        Guid ManagerProfileId,
        Guid UserId,
        string FullName,
        string Email,
        string? PhoneNumber,
        SystemManagerProfileStatus ProfileStatus,
        SystemManagerAvailabilityStatus Availability);

    private sealed record ActiveAssignmentRow(
        Guid AssignmentId,
        Guid SystemManagerProfileId,
        Guid OrderId,
        string OrderNumber,
        string TenantName,
        string FarmName,
        string ServiceCode,
        SurveyOrderStatus OrderStatus,
        SurveyOrderManagerAssignmentStatus AssignmentStatus,
        DateTimeOffset AssignedAt,
        DateTimeOffset? AcceptedAt,
        int? FlightDeadlineDays,
        DateTimeOffset? InitialFlightDeadlineAt,
        DateTimeOffset? CurrentFlightDeadlineAt,
        DateOnly? DeadlineLocalDate,
        string? DeadlineTimeZoneId,
        DateTimeOffset? FlightDeadlineStartAt);

    private sealed record OverrunSummaryRow(
        Guid AssignmentId,
        ManagerDeadlineOverrunKind Kind,
        DateTimeOffset DeadlineAtSubmissionUtc,
        ManagerDeadlineOverrunReviewStatus ReviewStatus,
        string EvidenceReference);
}
