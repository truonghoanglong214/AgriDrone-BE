namespace AgriDrone.Modules.Surveys.Domain;

public sealed class SurveyOrderManagerAssignment
{
    private SurveyOrderManagerAssignment() { }

    public Guid Id { get; private set; }
    public Guid SurveyOrderId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid FarmId { get; private set; }
    public Guid SystemManagerProfileId { get; private set; }
    public SurveyOrderManagerAssignmentStatus Status { get; private set; }
    public Guid AssignedBy { get; private set; }
    public DateTimeOffset AssignedAt { get; private set; }
    public string AssignmentReason { get; private set; } = null!;
    public Guid OperationId { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }
    public Guid? AcceptOperationId { get; private set; }
    public string? AcceptNote { get; private set; }
    public DateTimeOffset? RejectedAt { get; private set; }
    public Guid? RejectOperationId { get; private set; }
    public string? RejectionReason { get; private set; }
    public DateTimeOffset? CheckedOutAt { get; private set; }
    public Guid? CheckoutOperationId { get; private set; }
    public string? CheckoutNote { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public string? ReleaseReason { get; private set; }
    public Guid? FlightDeadlinePolicyVersionId { get; private set; }
    public int? FlightDeadlineDays { get; private set; }
    public DateTimeOffset? FlightDeadlineStartAt { get; private set; }
    public DateTimeOffset? InitialFlightDeadlineAt { get; private set; }
    public DateTimeOffset? CurrentFlightDeadlineAt { get; private set; }
    public DateOnly? DeadlineLocalDate { get; private set; }
    public string? DeadlineTimeZoneId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsActive =>
        Status is SurveyOrderManagerAssignmentStatus.Assigned or SurveyOrderManagerAssignmentStatus.Accepted;

    public static bool CanTransition(
        SurveyOrderManagerAssignmentStatus from,
        SurveyOrderManagerAssignmentStatus to) =>
        (from, to) switch
        {
            (SurveyOrderManagerAssignmentStatus.Assigned, SurveyOrderManagerAssignmentStatus.Accepted) => true,
            (SurveyOrderManagerAssignmentStatus.Assigned, SurveyOrderManagerAssignmentStatus.Rejected) => true,
            (SurveyOrderManagerAssignmentStatus.Assigned, SurveyOrderManagerAssignmentStatus.Reassigned) => true,
            (SurveyOrderManagerAssignmentStatus.Assigned, SurveyOrderManagerAssignmentStatus.Cancelled) => true,
            (SurveyOrderManagerAssignmentStatus.Accepted, SurveyOrderManagerAssignmentStatus.CheckedOut) => true,
            (SurveyOrderManagerAssignmentStatus.Accepted, SurveyOrderManagerAssignmentStatus.Reassigned) => true,
            (SurveyOrderManagerAssignmentStatus.Accepted, SurveyOrderManagerAssignmentStatus.Cancelled) => true,
            _ => false
        };

    public static SurveyOrderManagerAssignment CreateAssigned(
        Guid id,
        Guid surveyOrderId,
        Guid tenantId,
        Guid farmId,
        Guid systemManagerProfileId,
        Guid assignedBy,
        Guid operationId,
        string assignmentReason,
        DateTimeOffset assignedAt,
        Guid flightDeadlinePolicyVersionId,
        int flightDeadlineDays,
        string deadlineTimeZoneId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(surveyOrderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(farmId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(systemManagerProfileId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(assignedBy, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(flightDeadlinePolicyVersionId, Guid.Empty);
        if (flightDeadlineDays is < 1 or > 180)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidFlightDeadlineDays",
                "Flight deadline days must be between 1 and 180.");
        }

        if (string.IsNullOrWhiteSpace(deadlineTimeZoneId) || deadlineTimeZoneId.Trim().Length > 100)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidDeadlineTimeZone",
                "Deadline time zone id must be between 1 and 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(assignmentReason) || assignmentReason.Trim().Length > 500)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidReason",
                "Assignment reason must be between 1 and 500 characters.");
        }

        return new SurveyOrderManagerAssignment
        {
            Id = id,
            SurveyOrderId = surveyOrderId,
            TenantId = tenantId,
            FarmId = farmId,
            SystemManagerProfileId = systemManagerProfileId,
            Status = SurveyOrderManagerAssignmentStatus.Assigned,
            AssignedBy = assignedBy,
            AssignedAt = assignedAt,
            AssignmentReason = assignmentReason.Trim(),
            OperationId = operationId,
            FlightDeadlinePolicyVersionId = flightDeadlinePolicyVersionId,
            FlightDeadlineDays = flightDeadlineDays,
            DeadlineTimeZoneId = deadlineTimeZoneId.Trim(),
            CreatedAt = assignedAt,
            UpdatedAt = assignedAt
        };
    }

    public void Accept(Guid operationId, string? note, DateTimeOffset acceptedAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        EnsureCanTransition(SurveyOrderManagerAssignmentStatus.Accepted);
        var normalizedNote = NormalizeOptionalNote(note, 500, "AcceptNote");

        Status = SurveyOrderManagerAssignmentStatus.Accepted;
        AcceptOperationId = operationId;
        AcceptNote = normalizedNote;
        AcceptedAt = acceptedAt;
        UpdatedAt = acceptedAt;
    }

    public void Decline(Guid operationId, string reason, DateTimeOffset rejectedAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        EnsureCanTransition(SurveyOrderManagerAssignmentStatus.Rejected);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidRejectionReason",
                "Rejection reason must be between 1 and 500 characters.");
        }

        var normalizedReason = reason.Trim();
        Status = SurveyOrderManagerAssignmentStatus.Rejected;
        RejectOperationId = operationId;
        RejectionReason = normalizedReason;
        RejectedAt = rejectedAt;
        ReleasedAt = rejectedAt;
        ReleaseReason = normalizedReason;
        UpdatedAt = rejectedAt;
    }

    public void CheckOut(Guid operationId, string? note, DateTimeOffset checkedOutAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        EnsureCanTransition(SurveyOrderManagerAssignmentStatus.CheckedOut);
        var normalizedNote = NormalizeOptionalNote(note, 500, "CheckoutNote");

        Status = SurveyOrderManagerAssignmentStatus.CheckedOut;
        CheckoutOperationId = operationId;
        CheckoutNote = normalizedNote;
        CheckedOutAt = checkedOutAt;
        ReleasedAt = checkedOutAt;
        ReleaseReason = normalizedNote ?? "CHECKED_OUT";
        UpdatedAt = checkedOutAt;
    }

    public void MarkReassigned(string reason, DateTimeOffset releasedAt)
    {
        EnsureCanTransition(SurveyOrderManagerAssignmentStatus.Reassigned);
        var normalizedReason = NormalizeRequiredReleaseReason(reason, "REASSIGNED");

        Status = SurveyOrderManagerAssignmentStatus.Reassigned;
        ReleasedAt = releasedAt;
        ReleaseReason = normalizedReason;
        UpdatedAt = releasedAt;
    }

    public void MarkCancelled(string reason, DateTimeOffset releasedAt)
    {
        EnsureCanTransition(SurveyOrderManagerAssignmentStatus.Cancelled);
        var normalizedReason = NormalizeRequiredReleaseReason(reason, "ORDER_CANCELLED");

        Status = SurveyOrderManagerAssignmentStatus.Cancelled;
        ReleasedAt = releasedAt;
        ReleaseReason = normalizedReason;
        UpdatedAt = releasedAt;
    }

    public void ScheduleFlightDeadline(DateTimeOffset startAt, DateTimeOffset now)
    {
        // Legacy assignments without a policy remain exempt. Never reset a running deadline.
        if (!IsActive || FlightDeadlineDays is not int days || DeadlineTimeZoneId is null ||
            FlightDeadlineStartAt <= now)
        {
            return;
        }

        var deadline = ManagerFlightDeadlineCalculator.Calculate(startAt, days, DeadlineTimeZoneId);
        FlightDeadlineStartAt = startAt;
        InitialFlightDeadlineAt = deadline.DeadlineAtUtc;
        CurrentFlightDeadlineAt = deadline.DeadlineAtUtc;
        DeadlineLocalDate = deadline.DeadlineLocalDate;
        UpdatedAt = now;
    }

    public void ClearFutureFlightDeadline(DateTimeOffset now)
    {
        if (IsActive && FlightDeadlineStartAt > now)
        {
            FlightDeadlineStartAt = null;
            InitialFlightDeadlineAt = null;
            CurrentFlightDeadlineAt = null;
            DeadlineLocalDate = null;
            UpdatedAt = now;
        }
    }

    public bool CanRequestExtension(DateTimeOffset now) =>
        Status == SurveyOrderManagerAssignmentStatus.Accepted &&
        CurrentFlightDeadlineAt.HasValue && FlightDeadlineStartAt <= now;

    public void ApplyApprovedDeadlineExtension(
        DateTimeOffset newDeadlineAtUtc,
        DateOnly newLocalDate,
        int addedDays,
        DateTimeOffset updatedAt)
    {
        if (!CanRequestExtension(updatedAt))
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.FlightNotStarted",
                "An accepted assignment and a started flight deadline are required.");
        }

        if (addedDays is < 1 or > 180)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidExtensionDays",
                "Approved deadline extension days must be between 1 and 180.");
        }

        if (newDeadlineAtUtc <= CurrentFlightDeadlineAt)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidExtendedDeadline",
                "Extended flight deadline must be strictly later than current flight deadline.");
        }

        CurrentFlightDeadlineAt = newDeadlineAtUtc;
        DeadlineLocalDate = newLocalDate;
        UpdatedAt = updatedAt;
    }

    private void EnsureCanTransition(SurveyOrderManagerAssignmentStatus target)
    {
        if (!CanTransition(Status, target))
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.InvalidTransition",
                $"Cannot transition manager assignment from '{Status}' to '{target}'.");
        }
    }

    private static string? NormalizeOptionalNote(string? note, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }

        var trimmed = note.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new SurveyDomainException(
                "SurveyOrderManagerAssignment.NoteTooLong",
                $"{fieldName} cannot exceed {maxLength} characters.");
        }

        return trimmed;
    }

    private static string NormalizeRequiredReleaseReason(string? reason, string fallback)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return fallback;
        }

        var trimmed = reason.Trim();
        return trimmed.Length > 500 ? trimmed[..500] : trimmed;
    }
}
