using System.ComponentModel.DataAnnotations;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Api.Contracts.Surveys.V3;

public sealed record PublishManagerFlightDeadlinePolicyApiRequest(
    [param: Range(1, 90)] int DefaultDeadlineDays,
    [param: Range(1, 90)] int MinAllowedDeadlineDays,
    [param: Range(1, 180)] int MaxAllowedDeadlineDays,
    bool AllowPerOrderOverride,
    [param: Required, StringLength(100, MinimumLength = 1)] string TimeZoneId,
    [param: Range(0, int.MaxValue)] int? ExpectedLatestVersion,
    [param: Required, StringLength(100, MinimumLength = 1)] string ReasonCode,
    [param: StringLength(500)] string? EvidenceReference = null);

public sealed record SubmitManagerDeadlineOverrunRequest(
    [param: Required] ManagerDeadlineOverrunKind? Kind,
    [param: Required, StringLength(64, MinimumLength = 1)] string ReasonCode,
    [param: Required, StringLength(1000, MinimumLength = 10)] string ReasonDescription,
    [param: Required, StringLength(500, MinimumLength = 1)] string EvidenceReference,
    [param: Required, StringLength(300, MinimumLength = 5)] string EvidenceSummary,
    [param: Range(1, 90)] int? RequestedExtensionDays,
    [param: Required] Guid? OperationId);

public sealed record DecideManagerDeadlineOverrunRequest(
    bool Approved,
    [param: Required, StringLength(500, MinimumLength = 1)] string ReviewNote,
    [param: Range(1, 180)] int? ApprovedExtensionDays);
