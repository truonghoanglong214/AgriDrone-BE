using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace AgriDrone.UnitTests.Infrastructure.Surveys;

public sealed class SurveyRequestPersistenceModelTests
{
    [Fact]
    public void ReviewIdIsApplicationGenerated()
    {
        var options = new DbContextOptionsBuilder<SurveysDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=unused;Username=unused;Password=unused",
                npgsql => npgsql.UseNetTopologySuite())
            .Options;

        using var context = new SurveysDbContext(options);
        var entityType = context.Model.FindEntityType(
            typeof(SurveyRequestReview));
        var id = entityType?.FindProperty(nameof(SurveyRequestReview.Id));

        Assert.NotNull(id);
        Assert.Equal(ValueGenerated.Never, id.ValueGenerated);
        Assert.Null(id.GetDefaultValueSql());
    }

    [Fact]
    public void NewCustomerContextColumnsAreNullableAndNotPartOfAnAlternateKey()
    {
        var options = new DbContextOptionsBuilder<SurveysDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=unused;Username=unused;Password=unused",
                npgsql => npgsql.UseNetTopologySuite())
            .Options;

        using var context = new SurveysDbContext(options);
        var entityType = context.Model.FindEntityType(typeof(SurveyRequest));

        Assert.NotNull(entityType);
        Assert.True(entityType.FindProperty(nameof(SurveyRequest.TenantId))!.IsNullable);
        Assert.True(entityType.FindProperty(nameof(SurveyRequest.FarmId))!.IsNullable);
        Assert.DoesNotContain(
            entityType.GetKeys(),
            key => !key.IsPrimaryKey());
    }

    [Fact]
    public void OpenNewCustomerEmailIsUniquelyReservedAndNormalizedNameIndexed()
    {
        var options = new DbContextOptionsBuilder<SurveysDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=unused;Username=unused;Password=unused",
                npgsql => npgsql.UseNetTopologySuite())
            .Options;

        using var context = new SurveysDbContext(options);
        var entityType = context.Model.FindEntityType(typeof(SurveyRequest));
        var tenantCode = entityType?.FindProperty(
            nameof(SurveyRequest.TenantCode));
        var normalizedTenantName = entityType?.FindProperty(
            nameof(SurveyRequest.NormalizedTenantName));
        var emailIndex = entityType?.GetIndexes().Single(candidate =>
            candidate.GetDatabaseName() ==
                "ux_survey_requests_open_new_customer_email");
        var normalizedNameIndex = entityType?.GetIndexes().Single(candidate =>
            candidate.GetDatabaseName() ==
                "ix_survey_requests_normalized_tenant_name");

        Assert.NotNull(tenantCode);
        Assert.True(tenantCode.IsNullable);
        Assert.Equal(50, tenantCode.GetMaxLength());
        Assert.NotNull(normalizedTenantName);
        Assert.True(normalizedTenantName.IsNullable);
        Assert.Equal(150, normalizedTenantName.GetMaxLength());
        Assert.NotNull(emailIndex);
        Assert.True(emailIndex.IsUnique);
        Assert.Contains("SUBMITTED", emailIndex.GetFilter());
        Assert.Contains("UNDER_REVIEW", emailIndex.GetFilter());
        Assert.NotNull(normalizedNameIndex);
    }

    [Fact]
    public void OrderPersistsVersionedCompatibilityDecision()
    {
        var options = new DbContextOptionsBuilder<SurveysDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=unused;Username=unused;Password=unused",
                npgsql => npgsql.UseNetTopologySuite())
            .Options;

        using var context = new SurveysDbContext(options);
        var entityType = context.Model.FindEntityType(typeof(SurveyOrder));
        var policyVersion = entityType?.FindProperty(
            nameof(SurveyOrder.PreviousOrderCompatibilityPolicyVersion));
        var reason = entityType?.FindProperty(
            nameof(SurveyOrder.PreviousOrderCompatibilityReason));

        Assert.NotNull(policyVersion);
        Assert.NotNull(reason);
        Assert.Equal(100, policyVersion.GetMaxLength());
        Assert.Equal(100, reason.GetMaxLength());
    }
}
