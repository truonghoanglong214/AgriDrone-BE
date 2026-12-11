using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Orders;

public interface IManagerFlightDeadlineOverrunCoordinator
{
    Task<Result<DeadlineEvidenceUploadResult>> UploadEvidenceAsync(
        Guid orderId,
        Stream content,
        CancellationToken cancellationToken = default);

    Task<Result<ManagerDeadlineOverrunView>> SubmitOverrunAsync(
        Guid orderId,
        ManagerDeadlineOverrunKind kind,
        string reasonCode,
        string reasonDescription,
        string evidenceReference,
        string evidenceSummary,
        int? requestedExtensionDays,
        Guid operationId,
        CancellationToken cancellationToken = default);

    Task<Result<ManagerDeadlineOverrunView>> DecideOverrunAsync(
        Guid orderId,
        Guid overrunId,
        bool approved,
        string? reviewNote,
        int? approvedExtensionDays,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ManagerDeadlineOverrunView>>> GetOrderOverrunsAsync(
        Guid orderId,
        CancellationToken cancellationToken = default);

    Task<Result<Uri>> GetEvidenceDownloadUriAsync(
        Guid orderId,
        Guid overrunId,
        CancellationToken cancellationToken = default);
}

public sealed record ManagerDeadlineOverrunView(
    Guid Id,
    Guid AssignmentId,
    Guid SurveyOrderId,
    Guid SystemManagerProfileId,
    ManagerDeadlineOverrunKind Kind,
    string ReasonCode,
    string ReasonDescription,
    string EvidenceReference,
    string EvidenceSummary,
    int OverdueDurationMinutes,
    DateTimeOffset DeadlineAtSubmissionUtc,
    int? RequestedExtensionDays,
    Guid OperationId,
    Guid SubmittedBy,
    DateTimeOffset SubmittedAt,
    ManagerDeadlineOverrunReviewStatus ReviewStatus,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote,
    int? ApprovedExtensionDays,
    DateTimeOffset? NewFlightDeadlineAt,
    bool IsReplay = false);
