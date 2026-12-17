using AgriDrone.Database;
using AgriDrone.Database.Surveys;
using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class SurveyCustomerEmailRecipientResolverTests()
    : V303H2IntegrationTestBase("customer_email_resolver")
{
    [Fact]
    public async Task ResolveForOrderPrioritizesActiveOwnerThenFallsBackToSurveyRequestAndPendingInvitation()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.AwaitingAppointment);
        await using var dataSource = CreateDataSource(DatabaseName);
        var resolver = new SurveyCustomerEmailRecipientResolver(CreateSchemaOptions(dataSource));

        // 1) Active Tenant Owner takes priority
        var activeOwner = await resolver.ResolveForOrderAsync(seeded.OrderId, cancellationToken: CancellationToken.None);
        Assert.NotNull(activeOwner);
        Assert.Equal($"owner-{seeded.OwnerUserId:N}@test.local", activeOwner.Email);
        Assert.Equal("Owner User", activeOwner.DisplayName);
        Assert.Equal("Test Farm", activeOwner.FarmName);
        Assert.False(string.IsNullOrWhiteSpace(activeOwner.ServiceName));

        // 2) Review Focus #2: Unactivated NewCustomer (0 active Owner memberships) falls back to survey_requests.applicant_email
        await using (var db = CreateContext(DatabaseName))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM identity.tenant_memberships
                WHERE tenant_id = {seeded.TenantId};
                UPDATE survey.survey_requests
                SET applicant_email = 'new-customer@example.com',
                    applicant_name = 'Nguyễn Văn Mới'
                WHERE id = {seeded.RequestId};
                """);
        }

        var applicantFallback = await resolver.ResolveForOrderAsync(seeded.OrderId, cancellationToken: CancellationToken.None);
        Assert.NotNull(applicantFallback);
        Assert.Equal("new-customer@example.com", applicantFallback.Email);
        Assert.Equal("Nguyễn Văn Mới", applicantFallback.DisplayName);
        Assert.Equal("Test Farm", applicantFallback.FarmName);
        Assert.False(string.IsNullOrWhiteSpace(applicantFallback.ServiceName));

        // 3) Pending Owner invitation fallback when applicant_email is blank, also exercising shared DbTransaction
        await using (var db = CreateContext(DatabaseName))
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE survey.survey_requests
                SET applicant_email = ''
                WHERE id = {seeded.RequestId};
                """);

            var now = DateTimeOffset.UtcNow;
            var invitation = TenantInvitation.Create(
                seeded.TenantId,
                "pending-owner@example.com",
                TenantMemberRole.Owner,
                TenantInvitationPurpose.OwnerProvisioning,
                new string('a', 64),
                seeded.AdminUserId,
                now.AddDays(7),
                now,
                presetFullName: "Chủ Vườn Đang Chờ");
            db.Set<TenantInvitation>().Add(invitation);
            await db.SaveChangesAsync();

            var invitationFallback = await resolver.ResolveForOrderAsync(
                seeded.OrderId,
                tx.GetDbTransaction(),
                CancellationToken.None);

            Assert.NotNull(invitationFallback);
            Assert.Equal("pending-owner@example.com", invitationFallback.Email);
            Assert.Equal("Chủ Vườn Đang Chờ", invitationFallback.DisplayName);

            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task ResolveForQualityRefundPrioritizesActiveReporterEvenWithoutOrderFallback()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName, initialStatus: SurveyOrderStatus.Completed);
        await using var dataSource = CreateDataSource(DatabaseName);
        var resolver = new SurveyCustomerEmailRecipientResolver(CreateSchemaOptions(dataSource));
        var resultId = Guid.NewGuid();
        var refundCaseId = Guid.NewGuid();

        await using var db = CreateContext(DatabaseName);
        await using var tx = await db.Database.BeginTransactionAsync();

        // Remove all order-level email fallbacks so only the active reporter exists
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM identity.tenant_memberships
            WHERE tenant_id = {seeded.TenantId};
            UPDATE survey.survey_requests
            SET applicant_email = ''
            WHERE id = {seeded.RequestId};
            INSERT INTO survey.survey_results
                (id, survey_order_id, tenant_id, farm_id, service_type, status, provenance,
                 reviewed_by, reviewed_at, published_by, published_at)
            VALUES
                ({resultId}, {seeded.OrderId}, {seeded.TenantId}, {seeded.FarmId}, 'PLANT_HEALTH', 'PUBLISHED',
                 jsonb_build_object(), {seeded.AdminUserId}, NOW(), {seeded.AdminUserId}, NOW());
            INSERT INTO survey.quality_refund_cases
                (id, survey_order_id, tenant_id, farm_id, survey_result_id, reported_by,
                 reported_issues, description, recipient_bank_name, recipient_account_number,
                 recipient_account_name, status, created_at, updated_at)
            VALUES
                ({refundCaseId}, {seeded.OrderId}, {seeded.TenantId}, {seeded.FarmId}, {resultId}, {seeded.OwnerUserId},
                 '[]'::jsonb, 'Kiểm tra hoàn tiền', 'Vietcombank', '0123456789',
                 'OWNER USER', 'Submitted', NOW(), NOW());
            """);

        var resolved = await resolver.ResolveForQualityRefundAsync(
            refundCaseId,
            tx.GetDbTransaction(),
            CancellationToken.None);

        Assert.NotNull(resolved);
        Assert.Equal($"owner-{seeded.OwnerUserId:N}@test.local", resolved.Email);
        Assert.Equal("Owner User", resolved.DisplayName);
        Assert.Equal("Test Farm", resolved.FarmName);
        Assert.False(string.IsNullOrWhiteSpace(resolved.ServiceName));

        await tx.RollbackAsync();
    }

    private static NpgsqlDataSource CreateDataSource(string databaseName)
    {
        var builder = new NpgsqlDataSourceBuilder(BuildConnectionString(databaseName));
        PostgreSqlEnumMappings.ConfigureDataSource(builder);
        return builder.Build();
    }

    private static DbContextOptions<AgriDroneSchemaDbContext> CreateSchemaOptions(NpgsqlDataSource dataSource)
    {
        var options = new DbContextOptionsBuilder<AgriDroneSchemaDbContext>();
        AgriDroneSchemaDbContextOptions.Configure(options, dataSource);
        return options.Options;
    }
}
