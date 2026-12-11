using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Features.Requests.GetSurveyRequestDetail;
using AgriDrone.Modules.Surveys.Application.Features.Requests.GetSurveyRequestInbox;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Pagination;
using Xunit;

namespace AgriDrone.UnitTests.Application.Surveys;

public sealed class SurveyRequestDuplicateWarningHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task InboxHandlerOnlyChecksDuplicateFlagsForOpenNewCustomerRequests()
    {
        var submittedId = Guid.NewGuid();
        var underReviewId = Guid.NewGuid();
        var approvedId = Guid.NewGuid();
        var existingFarmId = Guid.NewGuid();

        var queries = new StubSurveyRequestQueries
        {
            InboxItems =
            [
                CreateInboxItem(submittedId, SurveyRequestKind.NewCustomer, SurveyRequestStatus.Submitted),
                CreateInboxItem(underReviewId, SurveyRequestKind.NewCustomer, SurveyRequestStatus.UnderReview),
                CreateInboxItem(approvedId, SurveyRequestKind.NewCustomer, SurveyRequestStatus.Approved),
                CreateInboxItem(existingFarmId, SurveyRequestKind.ExistingFarmSurvey, SurveyRequestStatus.Submitted)
            ]
        };
        var warningQuery = new SpyDuplicateWarningQuery
        {
            FlagsToReturn = new Dictionary<Guid, bool>
            {
                [submittedId] = true,
                [underReviewId] = false
            }
        };
        var handler = new GetSurveyRequestInboxQueryHandler(queries, warningQuery, new AdminExecutionContext());

        var result = await handler.Handle(
            new GetSurveyRequestInboxQuery(null, null, null, null, null),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([submittedId, underReviewId], warningQuery.RequestedIds);
        Assert.True(result.Value.Items.Single(item => item.Id == submittedId).HasPotentialDuplicateCompany);
        Assert.False(result.Value.Items.Single(item => item.Id == underReviewId).HasPotentialDuplicateCompany);
        Assert.False(result.Value.Items.Single(item => item.Id == approvedId).HasPotentialDuplicateCompany);
        Assert.False(result.Value.Items.Single(item => item.Id == existingFarmId).HasPotentialDuplicateCompany);
    }

    [Fact]
    public async Task DetailHandlerSkipsDuplicateWarningForAlreadyApprovedNewCustomerRequest()
    {
        var approvedId = Guid.NewGuid();
        var queries = new StubSurveyRequestQueries
        {
            Detail = CreateDetail(approvedId, SurveyRequestKind.NewCustomer, SurveyRequestStatus.Approved)
        };
        var warningQuery = new SpyDuplicateWarningQuery();
        var handler = new GetSurveyRequestDetailQueryHandler(queries, warningQuery, new AdminExecutionContext());

        var result = await handler.Handle(new GetSurveyRequestDetailQuery(approvedId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(warningQuery.DetailQueryCalled);
        Assert.NotNull(result.Value.DuplicateCompanyWarning);
        Assert.False(result.Value.DuplicateCompanyWarning!.HasPotentialDuplicate);
    }

    [Fact]
    public async Task DetailHandlerQueriesDuplicateWarningForUnderReviewNewCustomerRequest()
    {
        var reviewId = Guid.NewGuid();
        var queries = new StubSurveyRequestQueries
        {
            Detail = CreateDetail(reviewId, SurveyRequestKind.NewCustomer, SurveyRequestStatus.UnderReview)
        };
        var warningQuery = new SpyDuplicateWarningQuery
        {
            WarningToReturn = new SurveyRequestDuplicateCompanyWarning(
                HasPotentialDuplicate: true,
                MatchingTenants: [new DuplicateTenantMatch(Guid.NewGuid(), "TEN-001", "Agri Corp", "ACTIVE")],
                MatchingRequests: [])
        };
        var handler = new GetSurveyRequestDetailQueryHandler(queries, warningQuery, new AdminExecutionContext());

        var result = await handler.Handle(new GetSurveyRequestDetailQuery(reviewId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(warningQuery.DetailQueryCalled);
        Assert.Equal("agri corp", warningQuery.LastNormalizedName);
        Assert.True(result.Value.DuplicateCompanyWarning!.HasPotentialDuplicate);
        Assert.Single(result.Value.DuplicateCompanyWarning.MatchingTenants);
    }

    private static SurveyRequestInboxItem CreateInboxItem(
        Guid id,
        SurveyRequestKind kind,
        SurveyRequestStatus status) =>
        new(
            id,
            $"REQ-{id:N}"[..12],
            kind,
            status,
            Guid.NewGuid(),
            "MAP",
            TenantId: null,
            TenantCode: status == SurveyRequestStatus.Approved ? "TEN-001" : null,
            TenantName: kind == SurveyRequestKind.NewCustomer ? "Agri Corp" : null,
            FarmId: null,
            FarmName: "Farm A",
            ApproximateAreaHa: 10m,
            EstimatedPoleCount: 100,
            CreatedAt: Now,
            UpdatedAt: Now,
            Version: 1);

    private static SurveyRequestDetail CreateDetail(
        Guid id,
        SurveyRequestKind kind,
        SurveyRequestStatus status) =>
        new(
            id,
            $"REQ-{id:N}"[..12],
            kind,
            status,
            TenantId: null,
            FarmId: null,
            RequestedByUserId: null,
            TenantCode: status == SurveyRequestStatus.Approved ? "TEN-001" : null,
            TenantName: kind == SurveyRequestKind.NewCustomer ? "  Agri   Corp " : null,
            SurveyServiceId: Guid.NewGuid(),
            SurveyServiceCode: "MAP",
            SurveyServiceName: "Mapping",
            ApplicantName: "Nguyen Van A",
            ApplicantEmail: "a@example.com",
            ApplicantPhone: "0901234567",
            FarmName: "Farm A",
            FarmAddress: "Binh Thuan",
            ApproximateAreaHa: 10m,
            Longitude: 106.7,
            Latitude: 10.8,
            MapSrid: 4326,
            EstimatedPoleCount: 100,
            PreferredStartAt: null,
            PreferredEndAt: null,
            Notes: null,
            Version: 1,
            CreatedAt: Now,
            UpdatedAt: Now,
            Reviews: []);

    private sealed class StubSurveyRequestQueries : ISurveyRequestQueries
    {
        public IReadOnlyList<SurveyRequestInboxItem> InboxItems { get; init; } = [];
        public SurveyRequestDetail? Detail { get; init; }

        public Task<PagedResult<SurveyRequestInboxItem>> GetSystemAdminInboxAsync(
            SurveyRequestInboxFilter filter,
            PagedRequest page,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<SurveyRequestInboxItem>(
                InboxItems,
                page.PageNumber,
                page.PageSize,
                InboxItems.Count));

        public Task<SurveyRequestDetail?> GetSystemAdminDetailAsync(
            Guid surveyRequestId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Detail?.Id == surveyRequestId ? Detail : null);

        public Task<PagedResult<SurveyRequestHistoryItem>> GetTenantOwnerHistoryAsync(
            Guid tenantId,
            PagedRequest page,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class SpyDuplicateWarningQuery : ISurveyRequestDuplicateWarningQuery
    {
        public bool DetailQueryCalled { get; private set; }
        public string? LastNormalizedName { get; private set; }
        public Guid[] RequestedIds { get; private set; } = [];
        public SurveyRequestDuplicateCompanyWarning WarningToReturn { get; init; } =
            SurveyRequestDuplicateCompanyWarning.None;
        public Dictionary<Guid, bool> FlagsToReturn { get; init; } = new();

        public Task<SurveyRequestDuplicateCompanyWarning> GetWarningsForRequestAsync(
            Guid requestId,
            string? normalizedTenantName,
            CancellationToken cancellationToken = default)
        {
            DetailQueryCalled = true;
            LastNormalizedName = normalizedTenantName;
            return Task.FromResult(WarningToReturn);
        }

        public Task<IReadOnlyDictionary<Guid, bool>> GetDuplicateFlagsByRequestIdsAsync(
            IReadOnlyCollection<Guid> requestIds,
            CancellationToken cancellationToken = default)
        {
            RequestedIds = requestIds.ToArray();
            return Task.FromResult<IReadOnlyDictionary<Guid, bool>>(FlagsToReturn);
        }
    }

    private sealed class AdminExecutionContext : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId { get; } = Guid.NewGuid();
        public Guid CorrelationId { get; } = Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }
}
