namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

public sealed record DuplicateTenantMatch(
    Guid TenantId,
    string Code,
    string Name,
    string Status);

public sealed record DuplicateSurveyRequestMatch(
    Guid RequestId,
    string RequestNumber,
    string TenantName,
    string ApplicantEmail,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record SurveyRequestDuplicateCompanyWarning(
    bool HasPotentialDuplicate,
    IReadOnlyList<DuplicateTenantMatch> MatchingTenants,
    IReadOnlyList<DuplicateSurveyRequestMatch> MatchingRequests)
{
    public static SurveyRequestDuplicateCompanyWarning None { get; } =
        new(false, [], []);
}

public interface ISurveyRequestDuplicateWarningQuery
{
    Task<SurveyRequestDuplicateCompanyWarning> GetWarningsForRequestAsync(
        Guid requestId,
        string? normalizedTenantName,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, bool>> GetDuplicateFlagsByRequestIdsAsync(
        IReadOnlyCollection<Guid> requestIds,
        CancellationToken cancellationToken = default);
}
