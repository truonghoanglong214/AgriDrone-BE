using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SurveyRequestDuplicateWarningQuery(
    AgriDroneSchemaDbContext dbContext) : ISurveyRequestDuplicateWarningQuery
{
    public async Task<SurveyRequestDuplicateCompanyWarning> GetWarningsForRequestAsync(
        Guid requestId,
        string? normalizedTenantName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(normalizedTenantName))
        {
            return SurveyRequestDuplicateCompanyWarning.None;
        }

        var targetRequest = await dbContext.Set<SurveyRequest>()
            .AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new { request.Kind, request.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (targetRequest is not null &&
            (targetRequest.Kind != SurveyRequestKind.NewCustomer ||
             targetRequest.Status is not (SurveyRequestStatus.Submitted or SurveyRequestStatus.UnderReview)))
        {
            return SurveyRequestDuplicateCompanyWarning.None;
        }

        var normalized = normalizedTenantName.Trim();

        var tenantRows = await dbContext.Set<Tenant>()
            .AsNoTracking()
            .Where(tenant => tenant.DeletedAt == null && tenant.NormalizedName == normalized)
            .OrderBy(tenant => tenant.CreatedAt)
            .Select(tenant => new
            {
                tenant.Id,
                tenant.Code,
                tenant.Name,
                tenant.Status
            })
            .ToListAsync(cancellationToken);

        var matchingTenants = tenantRows
            .Select(tenant => new DuplicateTenantMatch(
                tenant.Id,
                tenant.Code,
                tenant.Name,
                MapTenantStatus(tenant.Status)))
            .ToArray();

        var requestRows = await dbContext.Set<SurveyRequest>()
            .AsNoTracking()
            .Where(request =>
                request.Id != requestId &&
                request.Kind == SurveyRequestKind.NewCustomer &&
                request.NormalizedTenantName == normalized &&
                (request.Status == SurveyRequestStatus.Submitted ||
                 request.Status == SurveyRequestStatus.UnderReview ||
                 request.Status == SurveyRequestStatus.Approved))
            .OrderByDescending(request => request.CreatedAt)
            .Select(request => new
            {
                request.Id,
                request.RequestNumber,
                request.TenantName,
                request.ApplicantEmail,
                request.Status,
                request.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var matchingRequests = requestRows
            .Select(request => new DuplicateSurveyRequestMatch(
                request.Id,
                request.RequestNumber,
                request.TenantName ?? string.Empty,
                request.ApplicantEmail,
                MapSurveyRequestStatus(request.Status),
                request.CreatedAt))
            .ToArray();

        var hasDuplicate = matchingTenants.Length > 0 || matchingRequests.Length > 0;
        return new SurveyRequestDuplicateCompanyWarning(
            hasDuplicate,
            matchingTenants,
            matchingRequests);
    }

    public async Task<IReadOnlyDictionary<Guid, bool>> GetDuplicateFlagsByRequestIdsAsync(
        IReadOnlyCollection<Guid> requestIds,
        CancellationToken cancellationToken = default)
    {
        if (requestIds.Count == 0)
        {
            return new Dictionary<Guid, bool>();
        }

        var targets = await dbContext.Set<SurveyRequest>()
            .AsNoTracking()
            .Where(request =>
                requestIds.Contains(request.Id) &&
                request.Kind == SurveyRequestKind.NewCustomer &&
                (request.Status == SurveyRequestStatus.Submitted ||
                 request.Status == SurveyRequestStatus.UnderReview) &&
                request.NormalizedTenantName != null)
            .Select(request => new { request.Id, request.NormalizedTenantName })
            .ToListAsync(cancellationToken);

        if (targets.Count == 0)
        {
            return requestIds.Distinct().ToDictionary(id => id, _ => false);
        }

        var normalizedNames = targets
            .Select(target => target.NormalizedTenantName!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var tenantNames = await dbContext.Set<Tenant>()
            .AsNoTracking()
            .Where(tenant =>
                tenant.DeletedAt == null &&
                normalizedNames.Contains(tenant.NormalizedName))
            .Select(tenant => tenant.NormalizedName)
            .Distinct()
            .ToListAsync(cancellationToken);
        var tenantNameSet = tenantNames.ToHashSet(StringComparer.Ordinal);

        var openOrApprovedRequests = await dbContext.Set<SurveyRequest>()
            .AsNoTracking()
            .Where(request =>
                request.Kind == SurveyRequestKind.NewCustomer &&
                request.NormalizedTenantName != null &&
                normalizedNames.Contains(request.NormalizedTenantName) &&
                (request.Status == SurveyRequestStatus.Submitted ||
                 request.Status == SurveyRequestStatus.UnderReview ||
                 request.Status == SurveyRequestStatus.Approved))
            .Select(request => new { request.Id, request.NormalizedTenantName })
            .ToListAsync(cancellationToken);

        var requestsByName = openOrApprovedRequests
            .GroupBy(row => row.NormalizedTenantName!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(row => row.Id).ToHashSet(),
                StringComparer.Ordinal);

        var flags = requestIds.Distinct().ToDictionary(id => id, _ => false);
        foreach (var target in targets)
        {
            var normalized = target.NormalizedTenantName!;
            var matchesTenant = tenantNameSet.Contains(normalized);
            var matchesOtherRequest =
                requestsByName.TryGetValue(normalized, out var ids) &&
                ids.Any(id => id != target.Id);

            flags[target.Id] = matchesTenant || matchesOtherRequest;
        }

        return flags;
    }

    private static string MapTenantStatus(GeneralStatus status) =>
        status switch
        {
            GeneralStatus.Active => "ACTIVE",
            GeneralStatus.Inactive => "INACTIVE",
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Unsupported tenant status.")
        };

    private static string MapSurveyRequestStatus(SurveyRequestStatus status) =>
        status switch
        {
            SurveyRequestStatus.Submitted => "SUBMITTED",
            SurveyRequestStatus.UnderReview => "UNDER_REVIEW",
            SurveyRequestStatus.Approved => "APPROVED",
            SurveyRequestStatus.Rejected => "REJECTED",
            SurveyRequestStatus.Withdrawn => "WITHDRAWN",
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Unsupported survey request status.")
        };
}
