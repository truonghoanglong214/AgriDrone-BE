using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Domain;
using NetTopologySuite.Geometries;
using Xunit;

namespace AgriDrone.UnitTests.Domain.SharedKernel;

public sealed class TenantCodeAndNameTests
{
    [Theory]
    [InlineData("  Công ty   Nông Nghiệp   Xanh ", "công ty nông nghiệp xanh")]
    [InlineData("AGRI\tDRONE\nVIETNAM", "agri drone vietnam")]
    public void NormalizeCollapsesWhitespaceAndLowercases(string input, string expected)
    {
        var normalized = TenantNameNormalizer.Normalize(input);

        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void NormalizeUnifiesDecomposedAndComposedVietnameseCharacters()
    {
        var composed = "Công ty Nông Nghiệp";
        var decomposed = composed.Normalize(System.Text.NormalizationForm.FormD);

        Assert.Equal(
            TenantNameNormalizer.Normalize(composed),
            TenantNameNormalizer.Normalize(decomposed));
    }

    [Fact]
    public void TenantCodeGeneratorProducesPrefixedCodeWithinMaxLength()
    {
        var code1 = TenantCodeGenerator.Generate();
        var code2 = TenantCodeGenerator.Generate();

        Assert.StartsWith("TEN-", code1, StringComparison.Ordinal);
        Assert.Equal(24, code1.Length);
        Assert.True(code1.Length <= 50);
        Assert.NotEqual(code1, code2);
    }

    [Fact]
    public void TenantCreatePopulatesNormalizedName()
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create(
            TenantCodeGenerator.Generate(),
            "  Trang Trại   Thanh Long   Bình Thuận ",
            GeneralStatus.Active,
            now);

        Assert.Equal("Trang Trại   Thanh Long   Bình Thuận", tenant.Name);
        Assert.Equal("trang trại thanh long bình thuận", tenant.NormalizedName);
    }

    [Fact]
    public void SurveyRequestNewCustomerAllowsNullTenantCodeInitiallyAndAssignsAtApproval()
    {
        var now = DateTimeOffset.UtcNow;
        var service = SurveyService.CreateV3("MAP", "Mapping", "Desc", now);
        var request = SurveyRequest.CreateNewCustomer(
            "REQ-001",
            service,
            RequestIdempotency.Create("public:test", "key-1"),
            "  Công Ty   A ",
            "Nguyen Van A",
            "a@example.com",
            "0901234567",
            "Farm A",
            "Address A",
            10m,
            new Point(106.7, 10.8) { SRID = 4326 },
            100,
            null,
            null,
            null,
            now);

        Assert.Null(request.TenantCode);
        Assert.Equal("công ty a", request.NormalizedTenantName);

        var code = TenantCodeGenerator.Generate();
        request.AssignProvisionedTenantCode(code, now.AddMinutes(5));

        Assert.Equal(code, request.TenantCode);
    }
}
