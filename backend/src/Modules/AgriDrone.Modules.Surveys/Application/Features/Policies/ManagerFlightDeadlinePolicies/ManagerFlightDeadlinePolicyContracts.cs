using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.ManagerFlightDeadlinePolicies;

public sealed record PublishManagerFlightDeadlinePolicyCommand(
    int DefaultDeadlineDays,
    int MinAllowedDeadlineDays,
    int MaxAllowedDeadlineDays,
    bool AllowPerOrderOverride,
    string TimeZoneId,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference = null)
    : IRequest<Result<PublishManagerFlightDeadlinePolicyResponse>>;

public sealed record PublishManagerFlightDeadlinePolicyResponse(
    Guid PolicyId,
    int VersionNumber,
    Guid? PredecessorVersionId,
    int DefaultDeadlineDays,
    int MinAllowedDeadlineDays,
    int MaxAllowedDeadlineDays,
    bool AllowPerOrderOverride,
    string TimeZoneId,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    string ReasonCode,
    string? EvidenceReference);

public sealed record GetManagerFlightDeadlinePoliciesQuery(int Offset, int Limit)
    : IRequest<ManagerFlightDeadlinePolicyItem[]>;

public sealed record GetActiveManagerFlightDeadlinePolicyQuery()
    : IRequest<Result<ManagerFlightDeadlinePolicyItem>>;

public sealed record ManagerFlightDeadlinePolicyItem(
    Guid Id,
    int VersionNumber,
    Guid? PredecessorVersionId,
    int DefaultDeadlineDays,
    int MinAllowedDeadlineDays,
    int MaxAllowedDeadlineDays,
    bool AllowPerOrderOverride,
    string TimeZoneId,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    string ReasonCode,
    string? EvidenceReference);
