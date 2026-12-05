using System.Data.Common;
using System.Text.Json;
using AgriDrone.Database;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Domain.Maps;
using AgriDrone.Modules.Farms.Domain.Maps.Staging;
using AgriDrone.Modules.Notifications.Domain.Notifications;
using AgriDrone.Modules.Plants.Domain.Conditions;
using AgriDrone.Modules.Plants.Domain.Plants;
using AgriDrone.Modules.Surveys;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Messaging;
using AgriDrone.SharedInfrastructure.Messaging.Outbox;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V3QualityRefundAndSettlementIntegrationTests : V303H2IntegrationTestBase
{
    private static readonly DateTimeOffset NoticeUtc = new(2026, 11, 10, 7, 0, 0, TimeSpan.Zero);
    private const string PoleCode = "POLE-A01";
    private const int PricePerPole = 100_000;
    private static readonly string Fingerprint = new('a', 64);

    public V3QualityRefundAndSettlementIntegrationTests() : base("v3_qrefund")
    {
    }

    [Fact]
    public async Task CompletedV3OrderWithLegacyNoticeCannotOpenClaimWithoutV3ReleaseProof()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.Completed);
        var now = DateTimeOffset.UtcNow;
        await using var provider = BuildWorkflowProvider(
            DatabaseName, seeded.OwnerUserId, seeded.TenantId, now.AddHours(-2), now);
        await using var scope = provider.CreateAsyncScope();
        var workflow = scope.ServiceProvider.GetRequiredService<IQualityRefundWorkflow>();
        var db = scope.ServiceProvider.GetRequiredService<SurveysDbContext>();

        var window = await workflow.GetOwnerClaimWindowAsync(seeded.OrderId, CancellationToken.None);
        Assert.True(window.IsSuccess);
        Assert.False(window.Value.CanReport);
        Assert.Null(window.Value.V3PublicationId);

        var report = await workflow.ReportAsync(
            seeded.OrderId,
            [new ReportedPoleIssue("POLE-A01", "WRONG_POLE", "Wrong pole mapping")],
            "The result points to a different pole", "evidence-valid",
            "Vietcombank", "0123456789", "OWNER TEST", CancellationToken.None,
            publicationId: Guid.NewGuid());

        Assert.True(report.IsFailure);
        Assert.Equal("QualityRefund.ReleaseUnavailable", report.Error.Code);
        Assert.False(await db.QualityRefundCases.AnyAsync(c => c.SurveyOrderId == seeded.OrderId));
    }

    private static ServiceProvider BuildWorkflowProvider(
        string databaseName,
        Guid actorId,
        Guid tenantId,
        DateTimeOffset noticeCreatedAt,
        DateTimeOffset now,
        V3ResultReleaseProof? proof = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AgriDrone"] = BuildConnectionString(databaseName),
                ["SurveyPayments:SePay:BaseUrl"] = "https://sandbox.sepay.local",
                ["SurveyPayments:SePay:MerchantId"] = "test-merchant",
                ["SurveyPayments:SePay:SecretKey"] = "test-secret"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<TimeProvider>(new FixedTimeProvider(now));
        services.AddScoped<IExecutionContext>(_ => new TestExecutionContext(actorId, tenantId));
        services.AddScoped<ISystemManagerAccessService, StubManagerAccess>();
        services.AddScoped<IAuditWriter, NoopAuditWriter>();
        services.AddScoped<IQualityRefundNoticeQuery>(_ => new FixedNoticeQuery(noticeCreatedAt));
        services.AddScoped<IRefundEvidenceStorage, AlwaysExistsEvidenceStorage>();
        services.AddSingleton<IIntegrationMessageSerializer, SystemTextJsonIntegrationMessageSerializer>();
        services.AddSingleton<OutboxMessageFactory>();
        services.AddAgriDroneDatabase(config);
        services.AddSurveysModule(config);
        services.AddSurveyApprovalPersistence(config);
        if (proof is not null)
        {
            services.AddSingleton<IV3ResultReleaseProofReader>(new FixedReleaseProofReader(proof));
            services.AddSingleton<IV3QualityRefundFundingReader, FixedFundingReader>();
            services.AddSingleton<IQualityRefundNotificationWriter, NoopRefundNoticeWriter>();
        }
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ReleaseTransactionKeepsThePinnedClaimWindowWhenTheActiveBundleChanges()
    {
        var oldOrder = await SeedV3OrderGraphAsync(DatabaseName, serviceCode: "MAP", pricePerPole: PricePerPole);
        var transitionAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddMinutes(5);
        await using var db = CreateContext(DatabaseName);
        var oldBundle = await db.Set<BusinessPolicyVersion>().SingleAsync(row => row.Id == oldOrder.PolicyVersionId);
        var oldClaim = await db.Set<ClaimPolicy>().SingleAsync(row => row.Id == oldBundle.ClaimPolicyId);
        var serviceId = await db.Set<SurveyOrder>().Where(row => row.Id == oldOrder.OrderId)
            .Select(row => row.SurveyServiceId).SingleAsync();
        var (activation, initialDecision) = BusinessPolicyActivation.CreateInitial(
            oldBundle.Id, Guid.NewGuid(), oldOrder.AdminUserId, transitionAt, "INIT");
        var enableRelease = activation.ApplyDecision(
            Guid.NewGuid(), oldBundle.Id, false, true, true, oldOrder.AdminUserId, transitionAt.AddSeconds(1), "ENABLE_TEST_RELEASE");
        db.AddRange(activation, initialDecision, enableRelease);
        await db.SaveChangesAsync();

        await using var provider = BuildWorkflowProvider(
            DatabaseName, oldOrder.OwnerUserId, oldOrder.TenantId, transitionAt, transitionAt.AddMinutes(2));
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var approvalContext = services.GetRequiredService<SurveyApprovalDbContext>();
        var resolver = services.GetRequiredService<ISurveyCommercialSnapshotResolver>();
        var first = await ResolveSnapshotAsync();
        AssertClaimTerms(first, oldClaim);

        var newClaim = ClaimPolicy.Create(
            Guid.NewGuid(), 2, oldClaim.Id, 14, oldClaim.TimeZoneId, oldClaim.ExcludeNoticeDate,
            transitionAt.AddMinutes(1), null, oldOrder.AdminUserId, transitionAt.AddMinutes(1), "CLAIM_V2");
        var newBundle = BusinessPolicyVersion.Create(
            Guid.NewGuid(), oldBundle.StreamKey, 2, oldBundle.Id, oldBundle.SurveyDepositPolicyId,
            newClaim.Id, oldBundle.CancellationPolicyId, oldBundle.ServiceRevisionIds, CurrencyCode.Vnd,
            transitionAt.AddMinutes(1), null, oldOrder.AdminUserId, transitionAt.AddMinutes(1), "BUNDLE_V2");
        db.AddRange(newClaim, newBundle);
        await db.SaveChangesAsync();
        AssertClaimTerms(await ResolveSnapshotAsync(), oldClaim);

        var switchBundle = activation.ApplyDecision(
            Guid.NewGuid(), newBundle.Id, false, true, true, oldOrder.AdminUserId, transitionAt.AddMinutes(1), "ACTIVATE_V2");
        db.Add(switchBundle);
        await db.SaveChangesAsync();
        AssertClaimTerms(await ResolveSnapshotAsync(), newClaim);

        var newOrder = await SeedV3OrderGraphAsync(
            DatabaseName, serviceCode: "MAP", pinnedBundleId: newBundle.Id, pricePerPole: PricePerPole);
        await SeedReleaseArtifactsAsync(oldOrder, transitionAt, SurveyOrderStatus.AwaitingSettlement);
        await SeedReleaseArtifactsAsync(newOrder, transitionAt, SurveyOrderStatus.AwaitingSettlement);

        var coordinator = services.GetRequiredService<ISurveySettlementReleaseCoordinator>();
        var releaseReader = services.GetRequiredService<IV3ResultReleaseProofReader>();
        foreach (var (order, policy) in new[] { (oldOrder, oldClaim), (newOrder, newClaim) })
        {
            var request = new EvaluateSurveySettlementReleaseRequest(
                order.OrderId, SurveyReleaseTriggerSource.RetryEvaluation, Guid.NewGuid(), Guid.NewGuid(), Fingerprint);
            var result = await coordinator.EvaluateAndReleaseAsync(request);
            Assert.True(result.IsReleased, result.ErrorMessage);
            var proof = await releaseReader.GetByOrderIdAsync(order.TenantId, order.OrderId);
            Assert.NotNull(proof);
            Assert.Equal(policy.Id, proof.ClaimPolicyVersionId);
            var noticeCreatedAt = await db.Database.SqlQuery<DateTimeOffset>($"""
                SELECT n.created_at AS "Value"
                FROM survey.v3_survey_releases r
                JOIN notification.notifications n ON n.id = r.notification_id
                WHERE r.id = {proof.PublicationId}
                """).SingleAsync();
            Assert.Equal(transitionAt.AddMinutes(2), noticeCreatedAt);
            Assert.Equal(noticeCreatedAt, proof.NoticeCreatedAt);
            var expectedDayOffset = policy.CalendarWindowDays + 1;
            var noticeDate = DateOnly.FromDateTime(proof.NoticeCreatedAt.ToOffset(TimeSpan.FromHours(7)).DateTime);
            var expected = new DateTimeOffset(
                noticeDate.AddDays(expectedDayOffset).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));
            Assert.Equal(expected.ToUniversalTime(), proof.ClaimDeadlineExclusiveUtc);

            var replay = await coordinator.EvaluateAndReleaseAsync(request);
            Assert.True(replay.IsReplay, replay.ErrorMessage);
            Assert.Equal(proof.ClaimDeadlineExclusiveUtc, replay.ReleaseProof?.ClaimDeadlineExclusiveUtc);
        }

        var oldProof = await releaseReader.GetByOrderIdAsync(oldOrder.TenantId, oldOrder.OrderId);
        Assert.NotNull(oldProof);
        var newestClaim = ClaimPolicy.Create(Guid.NewGuid(), 3, newClaim.Id, 21,
            newClaim.TimeZoneId, newClaim.ExcludeNoticeDate, transitionAt.AddHours(1), null,
            oldOrder.AdminUserId, transitionAt.AddHours(1), "CLAIM_V3");
        db.Add(newestClaim);
        await db.SaveChangesAsync();
        Assert.Equal(oldProof, await releaseReader.GetByOrderIdAsync(oldOrder.TenantId, oldOrder.OrderId));
        await using var laterProvider = BuildWorkflowProvider(
            DatabaseName, oldOrder.OwnerUserId, oldOrder.TenantId, oldProof.NoticeCreatedAt, transitionAt.AddDays(1));
        await using var laterScope = laterProvider.CreateAsyncScope();
        var window = await laterScope.ServiceProvider.GetRequiredService<IQualityRefundWorkflow>()
            .GetOwnerClaimWindowAsync(oldOrder.OrderId, CancellationToken.None);
        Assert.True(window.IsSuccess, window.Error.Description);
        Assert.True(window.Value.CanReport, window.Value.Reason);
        Assert.Equal(oldProof.NoticeCreatedAt, window.Value.NoticeCreatedAt);
        Assert.Equal(oldProof.ClaimDeadlineExclusiveUtc, window.Value.DeadlineExclusive);

        async Task<ResolvedSurveyCommercialSnapshot> ResolveSnapshotAsync()
        {
            var resolved = await approvalContext.ExecuteInTransactionAsync(token =>
                resolver.ResolveForApprovalAsync(serviceId, transitionAt, token));
            Assert.True(resolved.IsSuccess, resolved.Error.Description);
            return resolved.Value;
        }
    }

    [Theory]
    [InlineData(7, 17, -1)]
    [InlineData(7, 17, 0)]
    [InlineData(7, 17, 1)]
    [InlineData(14, 24, -1)]
    [InlineData(14, 24, 0)]
    [InlineData(14, 24, 1)]
    public async Task ClaimWorkflowUsesTheStoredReleaseDeadlineForReadsAndSubmissions(
        int claimDays, int utcDeadlineDay, int secondsFromDeadline)
    {
        var order = await SeedV3OrderGraphAsync(DatabaseName, serviceCode: "MAP", pricePerPole: PricePerPole);
        var artifacts = await SeedReleaseArtifactsAsync(order, NoticeUtc.AddHours(-1), SurveyOrderStatus.Completed);
        var deadline = new DateTimeOffset(2026, 11, utcDeadlineDay, 17, 0, 0, TimeSpan.Zero);
        var proof = new V3ResultReleaseProof(
            order.OrderId, order.TenantId, order.FarmId, Guid.NewGuid(), 1, null, false, false,
            false, null, artifacts.ApprovalId, artifacts.ApprovalFingerprint, artifacts.InvoiceId, artifacts.InvoiceFingerprint,
            "MAP", false, artifacts.MapId, artifacts.MapId, null, PricePerPole, "VND",
            NoticeUtc.AddHours(-1), NoticeUtc, NoticeUtc, NoticeUtc, Guid.NewGuid(), deadline, Guid.NewGuid());
        await using (var releaseDb = CreateContext(DatabaseName))
        {
            var notice = Notification.ForV3SurveyRelease(
                order.OwnerUserId, order.TenantId, order.FarmId, order.OrderId, NoticeUtc);
            releaseDb.Add(notice);
            await releaseDb.SaveChangesAsync();
            var receipt = new EvaluateSurveySettlementReleaseResult(
                SurveySettlementReleaseOutcome.Released, order.OrderId, ReleaseProof: proof);
            await new V3SurveyReleaseStore(releaseDb).InsertAsync(receipt, notice.Id, [], CancellationToken.None);
        }

        var now = deadline.AddSeconds(secondsFromDeadline);
        await using var provider = BuildWorkflowProvider(DatabaseName, order.OwnerUserId, order.TenantId, NoticeUtc, now, proof);
        await using var scope = provider.CreateAsyncScope();
        var workflow = scope.ServiceProvider.GetRequiredService<IQualityRefundWorkflow>();
        var db = scope.ServiceProvider.GetRequiredService<SurveysDbContext>();

        var window = await workflow.GetOwnerClaimWindowAsync(order.OrderId, CancellationToken.None);
        Assert.True(window.IsSuccess, window.Error.Description);
        Assert.Equal(proof.PublicationId, window.Value.V3PublicationId);
        Assert.Equal(NoticeUtc, window.Value.NoticeCreatedAt);
        Assert.Equal(deadline, window.Value.DeadlineExclusive);
        Assert.Equal(secondsFromDeadline < 0, window.Value.CanReport);

        var submission = await ReportAsync(workflow, order.OrderId, proof.PublicationId);
        if (secondsFromDeadline >= 0)
        {
            Assert.True(submission.IsFailure);
            Assert.Equal("QualityRefund.ClaimWindowClosed", submission.Error.Code);
            Assert.Equal(ErrorType.Conflict, submission.Error.Type);
            Assert.False(await db.QualityRefundCases.AnyAsync(row => row.SurveyOrderId == order.OrderId));
            return;
        }

        Assert.True(submission.IsSuccess, submission.Error.Description);
        Assert.Equal(1, await db.QualityRefundCases.CountAsync(row => row.SurveyOrderId == order.OrderId));
        if (claimDays == 14)
        {
            var refundCase = await db.QualityRefundCases.SingleAsync(row => row.SurveyOrderId == order.OrderId);
            refundCase.VerifyByManager(order.ManagerUserId, [new VerifiedPoleIssue(PoleCode, false, "Pole is correct")],
                "Reviewed", now, refundCase.Version);
            refundCase.Reject(order.AdminUserId, "No mapping error", now);
            await db.SaveChangesAsync();

            await using var laterProvider = BuildWorkflowProvider(
                DatabaseName, order.OwnerUserId, order.TenantId, NoticeUtc, deadline, proof);
            await using var laterScope = laterProvider.CreateAsyncScope();
            var laterWorkflow = laterScope.ServiceProvider.GetRequiredService<IQualityRefundWorkflow>();
            var laterWindow = await laterWorkflow.GetOwnerClaimWindowAsync(order.OrderId, CancellationToken.None);
            Assert.True(laterWindow.IsSuccess);
            Assert.Equal(deadline, laterWindow.Value.DeadlineExclusive);
            Assert.False(laterWindow.Value.CanReport);
            var retry = await ReportAsync(laterWorkflow, order.OrderId, proof.PublicationId);
            Assert.True(retry.IsFailure);
            Assert.Equal("QualityRefund.ClaimWindowClosed", retry.Error.Code);
            Assert.Equal(1, await db.QualityRefundCases.CountAsync(row => row.SurveyOrderId == order.OrderId));
        }
    }

    [Fact]
    public async Task LegacyClaimWindowStillUsesSevenCalendarDays()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, isFollowUp: true);
        await using var db = CreateContext(DatabaseName);
        var previousOrderId = await db.Set<SurveyOrder>().Where(row => row.Id == seeded.OrderId)
            .Select(row => row.PreviousCompatibleOrderId!.Value).SingleAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE survey.survey_orders SET scope = 'LEGACY', business_policy_version_id = NULL
            WHERE id = {previousOrderId}
            """);

        var deadline = new DateTimeOffset(2026, 11, 17, 17, 0, 0, TimeSpan.Zero);
        await using var provider = BuildWorkflowProvider(DatabaseName, seeded.OwnerUserId, seeded.TenantId, NoticeUtc, deadline);
        await using var scope = provider.CreateAsyncScope();
        var window = await scope.ServiceProvider.GetRequiredService<IQualityRefundWorkflow>()
            .GetOwnerClaimWindowAsync(previousOrderId, CancellationToken.None);
        Assert.True(window.IsSuccess, window.Error.Description);
        Assert.Equal(NoticeUtc, window.Value.NoticeCreatedAt);
        Assert.Equal(deadline, window.Value.DeadlineExclusive);
        Assert.False(window.Value.CanReport);
        Assert.Null(window.Value.V3PublicationId);
    }

    private static void AssertClaimTerms(ResolvedSurveyCommercialSnapshot snapshot, ClaimPolicy policy)
    {
        Assert.Equal(policy.Id, snapshot.ClaimPolicyId);
        Assert.Equal(policy.VersionNumber, snapshot.ClaimPolicyVersionNumber);
        Assert.Equal(policy.CalendarWindowDays, snapshot.ClaimWindowDays);
        Assert.Equal(policy.TimeZoneId, snapshot.ClaimTimeZoneId);
        Assert.Equal(policy.ExcludeNoticeDate, snapshot.ExcludeNoticeDate);
    }

    private static Task<Result<QualityRefundCaseView>> ReportAsync(
        IQualityRefundWorkflow workflow, Guid orderId, Guid publicationId) =>
        workflow.ReportAsync(orderId, [new ReportedPoleIssue(PoleCode, "WRONG_POLE", "Wrong pole mapping")],
            "The result points to a different pole", "evidence-valid", "Vietcombank",
            "0123456789", "OWNER TEST", CancellationToken.None, publicationId);

    private async Task<ReleaseArtifacts> SeedReleaseArtifactsAsync(
        V3OrderTestGraph seeded, DateTimeOffset recordedAt, SurveyOrderStatus targetStatus)
    {
        await using var db = CreateContext(DatabaseName);
        var prepared = await CreateCoordinator(db).PrepareAttemptAsync(new PrepareCaptureAttemptRequest(
            seeded.OrderId, await GetOrderVersionAsync(DatabaseName, seeded.OrderId), seeded.ManagerUserId,
            seeded.DroneId, "Prepare release fixture", Guid.NewGuid(), Guid.NewGuid(), Fingerprint));
        Assert.True(prepared.Success, prepared.ErrorMessage);

        var polygon = new Polygon(new LinearRing([
            new Coordinate(106.49, 10.49), new Coordinate(106.51, 10.49), new Coordinate(106.51, 10.51),
            new Coordinate(106.49, 10.51), new Coordinate(106.49, 10.49)])) { SRID = 4326 };
        var boundary = FarmBoundary.CreateDraft(
            seeded.TenantId, seeded.FarmId, 1, polygon, FarmBoundarySource.SystemManager,
            seeded.RequestId, seeded.ManagerUserId, recordedAt);
        var handoffId = Guid.NewGuid();
        var map = FarmBaseMapVersion.CreateFirstBaseline(new FarmBaseMapPublicationContext(
            seeded.OrderId, seeded.TenantId, seeded.FarmId, 1, sourceMissionId: prepared.MissionId,
            farmBoundaryVersionId: boundary.Id, handoffId: handoffId), recordedAt);
        map.ApproveInternal(seeded.ManagerUserId, recordedAt);
        var spatial = await db.Set<SpatialPolicy>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == SpatialPolicy.DefaultPolicyId);
        if (spatial is null)
        {
            spatial = SpatialPolicy.CreateDefault(
                recordedAt.AddDays(-1),
                seeded.AdminUserId,
                "INTEGRATION-TEST-DEFAULT-SPATIAL-POLICY");
            db.Set<SpatialPolicy>().Add(spatial);
            await db.SaveChangesAsync();
        }
        var batch = MappingCandidateBatch.Create(
            Guid.NewGuid(), MappingKind.FirstBaseline, handoffId, seeded.TenantId, seeded.FarmId, seeded.OrderId,
            prepared.MissionId, prepared.AttemptId, boundary.Id, map.Id, null, 0, 3, 2.5, Guid.NewGuid(),
            Fingerprint, Guid.NewGuid(), "test-model", "test-algorithm", "test-boundary", recordedAt,
            spatial.Id, spatial.PolicyFingerprint, spatial.BoundaryToleranceM, spatial.MatchingDistanceThresholdM,
            spatial.RowBearingToleranceDeg, spatial.GridSpacingToleranceM, recordedAt);
        batch.Approve(seeded.ManagerUserId, "Fixture review", recordedAt);
        batch.MarkApplied(recordedAt);
        var location = new Point(106.5, 10.5) { SRID = 4326 };
        var candidate = MappingCandidate.Create(
            Guid.NewGuid(), batch.Id, null, Guid.NewGuid(), null, [], location, 1, 1, 1m,
            "Inside", 10m, 1m, null, null, recordedAt);
        var profile = PlantProfile.Create(Guid.NewGuid(), seeded.TenantId, seeded.FarmId, PoleCode, location, map.Id, recordedAt);
        var healthId = await db.Set<HealthLevel>().Where(row => row.Code == "UNKNOWN").Select(row => row.Id).SingleAsync();
        var plant = Plant.CreateFromFarmMapping(
            Guid.NewGuid(), seeded.FarmId, PoleCode, location, map.Id, 1, 1, null, 1m, healthId, prepared.MissionId, recordedAt);
        plant.LinkPlantProfile(profile.Id);

        var countId = Guid.NewGuid();
        var item = SurveyOrderPoleCountSnapshotItem.Create(
            Guid.NewGuid(), countId, seeded.TenantId, seeded.FarmId, batch.Id, candidate.Id, candidate.CandidateId,
            profile.Id, location, "CreateNew", true, true, effectiveRowIndex: 1, effectiveColumnIndex: 1);
        var countFingerprint = SurveyOrderPoleCountSnapshot.ComputeEvidenceFingerprint(
            seeded.TenantId, seeded.OrderId, seeded.FarmId, prepared.MissionId, prepared.AttemptId,
            map.Id, boundary.Id, batch.Id, spatial.PolicyFingerprint, [item]);
        var count = SurveyOrderPoleCountSnapshot.Create(
            countId, seeded.OrderId, seeded.TenantId, seeded.FarmId, prepared.MissionId, prepared.AttemptId,
            map.Id, boundary.Id, batch.Id, spatial.Id, countFingerprint, [item], seeded.ManagerUserId, recordedAt);
        const string approvalReason = "Fixture approval";
        var approvalFingerprint = SurveyInternalApprovedResultRevision.ComputeEvidenceFingerprint(
            seeded.TenantId, seeded.OrderId, seeded.FarmId, 1, "MAP", false,
            prepared.AttemptId, prepared.MissionId, map.Id, map.Id, boundary.Id, count.Id, batch.Id, null,
            SurveyInternalApprovedResultRevision.DecisionApproved, SurveyInternalApprovedResultRevision.HealthNotAssessed,
            null, seeded.ManagerUserId, recordedAt, approvalReason, predecessorRevisionId: null);
        var approval = SurveyInternalApprovedResultRevision.Create(
            Guid.NewGuid(), seeded.TenantId, seeded.FarmId, seeded.OrderId, 1, "MAP", false,
            prepared.AttemptId, prepared.MissionId, map.Id, map.Id, boundary.Id, count.Id, batch.Id, null,
            SurveyInternalApprovedResultRevision.DecisionApproved, SurveyInternalApprovedResultRevision.HealthNotAssessed,
            null, seeded.ManagerUserId, recordedAt, approvalReason, approvalFingerprint);
        Assert.True(approval.IsSuccess, approval.Error.Description);

        var commercial = await db.Set<SurveyOrderCommercialSnapshot>().AsNoTracking()
            .SingleAsync(row => row.SurveyOrderId == seeded.OrderId);
        const string invoiceReason = "Fixture invoice";
        var invoiceFingerprint = SurveyInvoiceRevision.ComputeEvidenceFingerprint(
            seeded.TenantId, seeded.OrderId, seeded.FarmId, 1, approval.Value.Id, count.Id, 1,
            commercial.PriceVersionId, commercial.PricePerPole, "VND", commercial.BusinessPolicyVersionId,
            commercial.PricePerPole, commercial.DepositAmount, 0m, 0m, seeded.ManagerUserId, recordedAt,
            invoiceReason, predecessorRevisionId: null, zeroPoleApprovedBy: null,
            zeroPoleReasonCode: null, zeroPoleEvidenceReference: null);
        var invoice = SurveyInvoiceRevision.Create(
            Guid.NewGuid(), seeded.TenantId, seeded.FarmId, seeded.OrderId, 1, approval.Value.Id, count.Id, 1,
            commercial.PriceVersionId, commercial.PricePerPole, "VND", commercial.BusinessPolicyVersionId,
            commercial.DepositAmount, seeded.ManagerUserId, recordedAt, invoiceReason, invoiceFingerprint);
        Assert.True(invoice.IsSuccess, invoice.Error.Description);

        db.AddRange(boundary, map, batch, candidate, profile, plant, count, approval.Value, invoice.Value);
        await db.SaveChangesAsync();
        // Jump from preparation to the persisted starting state of the release/claim test.
        var order = await db.Set<SurveyOrder>().SingleAsync(row => row.Id == seeded.OrderId);
        var entry = db.Entry(order);
        entry.Property(row => row.Status).CurrentValue = targetStatus;
        entry.Property(row => row.FarmBaseMapVersionId).CurrentValue = map.Id;
        entry.Property(row => row.FarmBoundaryVersionId).CurrentValue = boundary.Id;
        entry.Property(row => row.VerifiedPoleCountSnapshotId).CurrentValue = count.Id;
        entry.Property(row => row.VerifiedBillablePoleCount).CurrentValue = 1;
        entry.Property(row => row.CurrentApprovedResultRevisionId).CurrentValue = approval.Value.Id;
        entry.Property(row => row.CurrentInvoiceRevisionId).CurrentValue = invoice.Value.Id;
        await db.SaveChangesAsync();
        return new ReleaseArtifacts(approval.Value.Id, approvalFingerprint, invoice.Value.Id, invoiceFingerprint, map.Id);
    }

    private sealed record ReleaseArtifacts(
        Guid ApprovalId, string ApprovalFingerprint, Guid InvoiceId, string InvoiceFingerprint, Guid MapId);

    private sealed class FixedReleaseProofReader(V3ResultReleaseProof proof) : IV3ResultReleaseProofReader
    {
        public Task<V3ResultReleaseProof?> GetByOrderIdAsync(Guid tenantId, Guid orderId, CancellationToken cancellationToken = default) =>
            Task.FromResult(tenantId == proof.TenantId && orderId == proof.OrderId ? proof : null);

        public Task<V3ResultReleaseProof?> GetByPublicationIdAsync(Guid tenantId, Guid publicationId, CancellationToken cancellationToken = default) =>
            Task.FromResult(tenantId == proof.TenantId && publicationId == proof.PublicationId ? proof : null);
    }

    private sealed class FixedFundingReader : IV3QualityRefundFundingReader
    {
        public Task<Result<V3QualityRefundFunding>> ReadAsync(
            SurveyOrder order, DbTransaction? transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new V3QualityRefundFunding(PricePerPole, 0m, PricePerPole, PricePerPole, false)));
    }

    private sealed class NoopRefundNoticeWriter : IQualityRefundNotificationWriter
    {
        public Task WriteAsync(DbTransaction transaction, QualityRefundCase refundCase, QualityRefundNotificationEvent notificationEvent,
            DateTimeOffset occurredAt, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedNoticeQuery(DateTimeOffset createdAt) : IQualityRefundNoticeQuery
    {
        public Task<DateTimeOffset?> GetCreatedAtAsync(Guid tenantId, Guid orderId, Guid resultId, CancellationToken cancellationToken) =>
            Task.FromResult<DateTimeOffset?>(createdAt);
    }

    private sealed class StubManagerAccess : ISystemManagerAccessService
    {
        public Task<SystemManagerFarmAccess> ResolveFarmAccessAsync(Guid farmId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SystemManagerFarmAccess.Denied("Not manager"));
    }

    private sealed class AlwaysExistsEvidenceStorage : IRefundEvidenceStorage
    {
        public Task<string> UploadAsync(Guid tenantId, Guid caseId, Stream content, CancellationToken cancellationToken) =>
            Task.FromResult("ref");
        public Task<bool> ExistsAsync(Guid tenantId, Guid caseId, string reference, CancellationToken cancellationToken) =>
            Task.FromResult(true);
        public Task<Uri> GetDownloadUriAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult(new Uri("https://example.invalid/evidence"));
    }

    private sealed class NoopAuditWriter : IAuditWriter
    {
        public void AddUserAction(IAuditLogSink sink, Guid tenantId, Guid? farmId, Guid actorId,
            Guid correlationId, string entityType, Guid entityId, string action,
            JsonDocument? oldData, JsonDocument? newData, DateTimeOffset createdAt) { }

        public void AddSystemAdminAction(IAuditLogSink sink, Guid actorId, Guid correlationId,
            string entityType, Guid entityId, string action, JsonDocument? oldData,
            JsonDocument? newData, DateTimeOffset createdAt) { }
    }
}
