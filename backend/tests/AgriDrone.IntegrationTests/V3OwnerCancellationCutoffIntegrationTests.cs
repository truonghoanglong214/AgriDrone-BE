using AgriDrone.Database.Surveys;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V3OwnerCancellationCutoffIntegrationTests : V303H2IntegrationTestBase
{
    public V3OwnerCancellationCutoffIntegrationTests() : base("owner_cutoff")
    {
    }

    [Fact]
    public async Task MigrationBackfillsExistingPolicyAndOrderSnapshotWithZero()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        await using var context = CreateContext(DatabaseName);
        var migrator = context.GetService<IMigrator>();

        // Keep the seeded policy and order while returning their schema to its prior version.
        await migrator.MigrateAsync("20261130150000_MappingMatchDistanceConfirmation");
        await migrator.MigrateAsync();

        var snapshot = await context.Set<SurveyOrderCommercialSnapshot>().AsNoTracking()
            .SingleAsync(row => row.SurveyOrderId == seeded.OrderId);
        var policy = await context.Set<CancellationPolicy>().AsNoTracking()
            .SingleAsync(row => row.Id == snapshot.CancellationPolicyId);

        Assert.Equal(0, policy.OwnerCancellationCutoffHours);
        Assert.Equal(0, snapshot.OwnerCancellationCutoffHours);
        Assert.Null(await context.Set<SurveyOrder>().AsNoTracking()
            .Where(row => row.Id == seeded.OrderId)
            .Select(row => row.LastOwnerConfirmedCaptureStartAt)
            .SingleAsync());
    }

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, false, false)]
    public async Task OwnerListAndDetailReturnTheSameCancellationState(
        bool confirmed, bool hasSnapshot, bool hasRecordedStart, bool canCancel)
    {
        const int hours = 24;
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).AddDays(1);
        var captureStart = now.AddDays(2);
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: confirmed ? SurveyOrderStatus.ReadyForCapture : SurveyOrderStatus.AwaitingAppointment,
            hasConfirmedAppointment: confirmed,
            isFollowUp: true,
            ownerCancellationCutoffHours: hours,
            proposedCaptureStartAt: captureStart,
            hasRecordedConfirmedCaptureStart: hasRecordedStart);
        await using var context = CreateContext(DatabaseName);
        if (!hasSnapshot)
        {
            await context.Set<SurveyOrderCommercialSnapshot>()
                .Where(row => row.SurveyOrderId == seeded.OrderId).ExecuteDeleteAsync();
        }

        var clock = new TestClock(now);
        var queries = new V3TenantOwnerSurveyOrderQueries(context, clock);
        var page = await queries.GetPageAsync(seeded.TenantId, null, new PagedRequest(1, 1), CancellationToken.None);
        Assert.Equal(2L, page.TotalCount);
        Assert.True(page.HasNextPage);
        var item = Assert.Single(page.Items);
        Assert.Equal(seeded.OrderId, item.SurveyOrderId);
        var detail = await queries.GetByIdAsync(seeded.TenantId, seeded.OrderId, CancellationToken.None);
        Assert.Equal(item, detail);
        Assert.Equal(canCancel, item.CanCancelDirectly);
        Assert.Equal(hasRecordedStart ? captureStart.AddHours(-hours) : null, item.CancellationDeadlineAt);
        Assert.Equal(!confirmed && hasSnapshot ? captureStart.AddHours(-hours) : null,
            item.ProposedAppointmentCancellationDeadlineAt);

        var secondPage = await queries.GetPageAsync(seeded.TenantId, null, new PagedRequest(2, 1), CancellationToken.None);
        var previousOrder = Assert.Single(secondPage.Items);
        Assert.Equal(SurveyOrderStatus.Completed, previousOrder.Status);
        Assert.False(previousOrder.CanCancelDirectly);
        Assert.Null(await queries.GetByIdAsync(Guid.NewGuid(), item.SurveyOrderId, CancellationToken.None));
    }

    [Fact]
    public async Task PositiveCutoffWithConfirmedAppointmentButNoRecordedStartIsUnavailable()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, ownerCancellationCutoffHours: 24);
        await using var context = CreateContext(DatabaseName);

        var item = await new V3TenantOwnerSurveyOrderQueries(context, TimeProvider.System)
            .GetByIdAsync(seeded.TenantId, seeded.OrderId, CancellationToken.None);

        Assert.NotNull(item);
        Assert.False(item.CanCancelDirectly);
        Assert.Null(item.CancellationDeadlineAt);
        Assert.Null(item.ProposedAppointmentCancellationDeadlineAt);
    }
}
