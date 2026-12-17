namespace AgriDrone.Modules.Surveys.Domain;

public sealed class ManagerFlightDeadlineOverrun
{
    private ManagerFlightDeadlineOverrun() { }

    public Guid Id { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid SurveyOrderId { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid FarmId { get; private set; }
    public Guid SystemManagerProfileId { get; private set; }
    public ManagerDeadlineOverrunKind Kind { get; private set; }
    public string ReasonCode { get; private set; } = null!;
    public string ReasonDescription { get; private set; } = null!;
    public string EvidenceReference { get; private set; } = null!;
    public string EvidenceSummary { get; private set; } = null!;
    public int OverdueDurationMinutes { get; private set; }
    public DateTimeOffset DeadlineAtSubmissionUtc { get; private set; }
    public int? RequestedExtensionDays { get; private set; }
    public Guid OperationId { get; private set; }
    public Guid SubmittedBy { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public ManagerDeadlineOverrunReviewStatus ReviewStatus { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public int? ApprovedExtensionDays { get; private set; }
    public DateTimeOffset? NewFlightDeadlineAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static bool CanTransition(
        ManagerDeadlineOverrunReviewStatus from,
        ManagerDeadlineOverrunReviewStatus to) =>
        from == ManagerDeadlineOverrunReviewStatus.PendingAdminReview &&
        to is ManagerDeadlineOverrunReviewStatus.Approved or ManagerDeadlineOverrunReviewStatus.Rejected;

    public static ManagerFlightDeadlineOverrun Create(
        Guid id,
        Guid assignmentId,
        Guid surveyOrderId,
        Guid tenantId,
        Guid farmId,
        Guid systemManagerProfileId,
        ManagerDeadlineOverrunKind kind,
        string reasonCode,
        string reasonDescription,
        string evidenceReference,
        string evidenceSummary,
        DateTimeOffset deadlineAtSubmissionUtc,
        int? requestedExtensionDays,
        Guid operationId,
        Guid submittedBy,
        DateTimeOffset submittedAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(assignmentId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(surveyOrderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(farmId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(systemManagerProfileId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(submittedBy, Guid.Empty);

        var normalizedReasonCode = ManagerDeadlineOverrunReasonCodes.Normalize(reasonCode);

        var trimmedDescription = reasonDescription?.Trim() ?? string.Empty;
        if (trimmedDescription.Length is < 10 or > 1000)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidDescription",
                "Reason description must be between 10 and 1000 characters.");
        }

        var trimmedEvidenceRef = evidenceReference?.Trim() ?? string.Empty;
        if (trimmedEvidenceRef.Length is 0 or > 500)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidEvidenceReference",
                "Evidence reference must be between 1 and 500 characters.");
        }

        var trimmedEvidenceSummary = evidenceSummary?.Trim() ?? string.Empty;
        if (trimmedEvidenceSummary.Length is < 5 or > 300)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidEvidenceSummary",
                "Evidence summary must be between 5 and 300 characters.");
        }

        if (kind == ManagerDeadlineOverrunKind.ExtensionRequest)
        {
            if (requestedExtensionDays is not int reqDays || reqDays is < 1 or > 90)
            {
                throw new SurveyDomainException(
                    "ManagerDeadlineOverrun.InvalidRequestedExtensionDays",
                    "RequestedExtensionDays must be between 1 and 90 for extension requests.");
            }
        }
        else if (requestedExtensionDays is int reqDays && reqDays is < 1 or > 90)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidRequestedExtensionDays",
                "RequestedExtensionDays must be between 1 and 90 when provided.");
        }

        var overdueMinutes = submittedAt > deadlineAtSubmissionUtc
            ? (int)Math.Min(int.MaxValue, Math.Ceiling((submittedAt - deadlineAtSubmissionUtc).TotalMinutes))
            : 0;

        return new ManagerFlightDeadlineOverrun
        {
            Id = id,
            AssignmentId = assignmentId,
            SurveyOrderId = surveyOrderId,
            TenantId = tenantId,
            FarmId = farmId,
            SystemManagerProfileId = systemManagerProfileId,
            Kind = kind,
            ReasonCode = normalizedReasonCode,
            ReasonDescription = trimmedDescription,
            EvidenceReference = trimmedEvidenceRef,
            EvidenceSummary = trimmedEvidenceSummary,
            OverdueDurationMinutes = overdueMinutes,
            DeadlineAtSubmissionUtc = deadlineAtSubmissionUtc,
            RequestedExtensionDays = requestedExtensionDays,
            OperationId = operationId,
            SubmittedBy = submittedBy,
            SubmittedAt = submittedAt,
            ReviewStatus = ManagerDeadlineOverrunReviewStatus.PendingAdminReview,
            CreatedAt = submittedAt,
            UpdatedAt = submittedAt
        };
    }

    public void Approve(
        Guid reviewedBy,
        string reviewNote,
        int? approvedExtensionDays,
        DateTimeOffset? newFlightDeadlineAt,
        DateTimeOffset reviewedAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(reviewedBy, Guid.Empty);
        EnsureCanTransition(ManagerDeadlineOverrunReviewStatus.Approved);

        var trimmedNote = NormalizeReviewNote(reviewNote);
        if (approvedExtensionDays.HasValue && approvedExtensionDays.Value < 1)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidApprovedExtensionDays",
                "ApprovedExtensionDays must be at least 1.");
        }

        if (approvedExtensionDays.HasValue && !newFlightDeadlineAt.HasValue)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.MissingNewDeadline",
                "NewFlightDeadlineAt is required when extension days are approved.");
        }

        ReviewStatus = ManagerDeadlineOverrunReviewStatus.Approved;
        ReviewedBy = reviewedBy;
        ReviewedAt = reviewedAt;
        ReviewNote = trimmedNote;
        ApprovedExtensionDays = approvedExtensionDays;
        NewFlightDeadlineAt = newFlightDeadlineAt;
        UpdatedAt = reviewedAt;
    }

    public void Reject(
        Guid reviewedBy,
        string reviewNote,
        DateTimeOffset reviewedAt)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(reviewedBy, Guid.Empty);
        EnsureCanTransition(ManagerDeadlineOverrunReviewStatus.Rejected);

        var trimmedNote = NormalizeReviewNote(reviewNote);
        ReviewStatus = ManagerDeadlineOverrunReviewStatus.Rejected;
        ReviewedBy = reviewedBy;
        ReviewedAt = reviewedAt;
        ReviewNote = trimmedNote;
        UpdatedAt = reviewedAt;
    }

    private void EnsureCanTransition(ManagerDeadlineOverrunReviewStatus target)
    {
        if (!CanTransition(ReviewStatus, target))
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidTransition",
                $"Cannot transition overrun record from '{ReviewStatus}' to '{target}'.");
        }
    }

    private static string NormalizeReviewNote(string? reviewNote)
    {
        var trimmed = reviewNote?.Trim() ?? string.Empty;
        if (trimmed.Length is < 1 or > 500)
        {
            throw new SurveyDomainException(
                "ManagerDeadlineOverrun.InvalidReviewNote",
                "Admin review note must be between 1 and 500 characters.");
        }

        return trimmed;
    }
}
