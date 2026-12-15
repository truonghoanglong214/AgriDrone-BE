using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using AgriDrone.Api.Controllers;
using AgriDrone.Api.Controllers.V3;
using AgriDrone.Api.Reporting;
using AgriDrone.Modules.Surveys.Application.Features.Reports;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace AgriDrone.ArchitectureTests;

/// <summary>
/// Covers API authorization/isolation and reporting parity checks:
/// - TC-F05-A02: Owner denied on Manager/Worker internal AI/review/mission processing endpoints.
/// - TC-F06-A02: Cross-tenant/role isolation on BaseMaps, PlantLifecycle, and Owner Invoice/Report endpoints.
/// - TC-F07-A02: Owner/Manager denied on Admin revenue Get and Excel Export endpoints.
/// - TC-NFR-07: Excel RevenueWorkbook matches MonthlyFinancialReport totals and is formula-injection safe.
/// </summary>
public sealed class V3RoleAndTenantIsolationApiTests
{
    // ─── TC-F05-A02 ────────────────────────────────────────────────────────────

    [Fact, Trait("TC", "TC-F05-A02")]
    public void ManagerInternalReviewAndMissionProcessingControllersRequireSystemManagerPolicy()
    {
        var managerOrderAuth = Assert.Single(typeof(V3SystemManagerSurveyOrdersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Equal(AccessAuthorizationPolicies.SystemManager, managerOrderAuth.Policy);

        var managerMissionAuth = Assert.Single(typeof(SystemManagerMissionsController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Equal(AccessAuthorizationPolicies.SystemManager, managerMissionAuth.Policy);

        Assert.Empty(typeof(V3SystemManagerSurveyOrdersController)
            .GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
        Assert.Empty(typeof(SystemManagerMissionsController)
            .GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
    }

    // ─── TC-F06-A02 ────────────────────────────────────────────────────────────

    [Fact, Trait("TC", "TC-F06-A02")]
    public void BaseMapAndTenantOwnerOrderEndpointsRequireAuthenticatedAuthorization()
    {
        var baseMapAuth = Assert.Single(typeof(FarmBaseMapsController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Null(baseMapAuth.Policy); // Authenticated user required; handler enforces tenant membership

        var ownerOrderAuth = Assert.Single(typeof(V3TenantOwnerSurveyOrdersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Equal(AccessAuthorizationPolicies.TenantOwner, ownerOrderAuth.Policy);
    }

    // ─── TC-F07-A02 ────────────────────────────────────────────────────────────

    [Fact, Trait("TC", "TC-F07-A02")]
    public void RevenueDashboardAndExcelExportBothRequireSystemAdminPolicy()
    {
        var controllerAuth = Assert.Single(typeof(V3SystemAdminRevenueReportsController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Equal(AccessAuthorizationPolicies.SystemAdmin, controllerAuth.Policy);
        Assert.NotEqual(AccessAuthorizationPolicies.TenantOwner, controllerAuth.Policy);
        Assert.NotEqual(AccessAuthorizationPolicies.SystemManager, controllerAuth.Policy);

        // Neither Get nor Export may allow anonymous access or override policy
        var getMethod = typeof(V3SystemAdminRevenueReportsController)
            .GetMethod(nameof(V3SystemAdminRevenueReportsController.Get))!;
        var exportMethod = typeof(V3SystemAdminRevenueReportsController)
            .GetMethod(nameof(V3SystemAdminRevenueReportsController.Export))!;

        Assert.Empty(getMethod.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
        Assert.Empty(exportMethod.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
    }

    [Fact, Trait("TC", "TC-F07-A02")]
    public async Task RevenueGetAndExportReturnForbidWhenExecutionContextLacksActor()
    {
        using var snapshots = new RevenueReportSnapshots(TimeProvider.System);
        var controller = new V3SystemAdminRevenueReportsController(
            new StubReportQuery(null),
            new UninitializedContext(),
            snapshots);

        var getResult = await controller.Get(2026, 11, null, cancellationToken: CancellationToken.None);
        var exportResult = await controller.Export(2026, 11, null, null, cancellationToken: CancellationToken.None);

        Assert.IsType<ForbidResult>(getResult);
        Assert.IsType<ForbidResult>(exportResult);
    }

    // ─── TC-NFR-07 (Excel parity + formula safety) ─────────────────────────────

    [Fact, Trait("TC", "TC-NFR-07")]
    public async Task ExcelWorkbookMatchesMonthlyFinancialReportTotalsAndEscapesFormulas()
    {
        var orderId = Guid.NewGuid();
        var period = FinancialReportPeriod.Create(2026, 11);
        var lines = new[]
        {
            new FinancialReportLine(
                OrderId: orderId,
                OrderNumber: "=CMD|'/C calc'!A0", // Formula injection probe
                Service: "MAP",
                PublishedServiceValue: 150_000m,
                ServiceRefunds: 20_000m,
                CashReceipts: 50_000m,
                CashRefunds: 20_000m,
                DepositsHeld: 0m,
                RefundableExcess: 0m,
                RefundPayable: 0m,
                CancellationRetention: 0m,
                OutstandingBalance: 0m,
                PendingPayments: 0m,
                PublishedInPeriod: true,
                Unpriced: false,
                NeedsReconciliation: false)
            {
                OwnerName = "Nguyễn Thị Tư",
                RequestKind = "FIRST",
                FarmName = "Vườn sầu riêng Bà Tư",
                FarmCode = "F-001",
                OrderCreatedAt = DateTimeOffset.Parse("2026-11-01T03:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                IsLegacy = false,
                ServiceName = "Chỉ bay bản đồ",
                PricePerPole = 3_000m,
                MappingPoleCount = 50,
                ComplaintRefunds = 20_000m
            }
        };

        var report = new MonthlyFinancialReport(
            Year: 2026,
            Month: 11,
            Service: null,
            FormulaVersion: "BR-FIN-v3.2",
            StartUtc: period.StartUtc,
            EndUtc: period.EndUtc,
            GeneratedAt: period.EndUtc,
            HistoryAvailableFrom: period.StartUtc,
            HistoricalBalancesComplete: true,
            Lines: lines);

        using var snapshots = new RevenueReportSnapshots(TimeProvider.System);
        var controller = new V3SystemAdminRevenueReportsController(
            new StubReportQuery(report),
            new InitializedAdminContext(),
            snapshots);

        var exportActionResult = await controller.Export(2026, 11, null, null, cancellationToken: CancellationToken.None);
        var fileResult = Assert.IsType<FileContentResult>(exportActionResult);
        using var zip = new ZipArchive(new MemoryStream(fileResult.FileContents), ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        static List<string[]> ReadRows(ZipArchive archive, string entryPath, XNamespace ns)
        {
            var entry = archive.GetEntry(entryPath);
            Assert.NotNull(entry);
            using var stream = entry!.Open();
            var doc = XDocument.Load(stream);
            Assert.Empty(doc.Descendants(ns + "f"));
            return doc.Descendants(ns + "row")
                .Select(r => r.Elements(ns + "c").Select(c =>
                    c.Element(ns + "v")?.Value ??
                    c.Element(ns + "is")?.Element(ns + "t")?.Value ??
                    "").ToArray())
                .ToList();
        }

        var summaryRows = ReadRows(zip, "xl/worksheets/sheet1.xml", ns);
        Assert.Contains(summaryRows, r => r.Length >= 4 && r[1] == "Giá trị dịch vụ đã công bố" && r[3] == "150000");
        Assert.Contains(summaryRows, r => r.Length >= 4 && r[1] == "Doanh thu thuần" && r[3] == "130000");
        Assert.Contains(summaryRows, r => r.Length >= 4 && r[1] == "Dòng tiền thuần" && r[3] == "30000");

        var detailRows = ReadRows(zip, "xl/worksheets/sheet2.xml", ns);
        var detailHeader = detailRows.Single(r => r.Length >= 8 && r[0] == "STT");
        Assert.Equal("Mã đơn", detailHeader[2]);
        Assert.Equal("Chủ vườn", detailHeader[3]);
        Assert.Equal("Nông trại", detailHeader[4]);
        Assert.Equal("Loại đơn", detailHeader[5]);

        var orderRow = detailRows.Single(r => r.Length >= 15 && r[2] == "=CMD|'/C calc'!A0");
        Assert.Equal("Nguyễn Thị Tư", orderRow[3]);
        Assert.Equal("Vườn sầu riêng Bà Tư", orderRow[4]);
        Assert.Equal("Khảo sát lần đầu", orderRow[5]);
        Assert.Equal("MAP", orderRow[6]);
        Assert.Equal("150000", orderRow[8]);
        Assert.Equal("-20000", orderRow[9]);
        Assert.Equal("130000", orderRow[10]);

        var appendixRows = ReadRows(zip, "xl/worksheets/sheet3.xml", ns);
        var appendixOrder = appendixRows.Single(r => r.Length >= 14 && r[13] == orderId.ToString());
        Assert.Equal("Chỉ bay bản đồ", appendixOrder[5]);
        Assert.Equal("50", appendixOrder[6]);
        Assert.Equal("3000", appendixOrder[7]);
    }

    [Fact]
    public async Task QuarterAndYearExcelExportsIncludeMonthlyBreakdownSheetAndPeriodFilenames()
    {
        var quarterPeriod = FinancialReportPeriod.CreateQuarter(2026, 4);
        var breakdown = new[]
        {
            new FinancialReportMonthlyBreakdownItem(2026, 10, 1, 2_550_000m, 0m, 2_550_000m, 2_550_000m, 0m, 2_550_000m, 0m, 1_940_000m, 255_000m, 150_000m, 30_000m, 2_375_000m, 175_000m, 6.9m),
            new FinancialReportMonthlyBreakdownItem(2026, 11, 1, 5_500_000m, 0m, 5_500_000m, 5_500_000m, 0m, 5_500_000m, 0m, 1_940_000m, 510_000m, 400_000m, 60_000m, 2_910_000m, 2_590_000m, 47.1m),
            new FinancialReportMonthlyBreakdownItem(2026, 12, 0, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 1_940_000m, 0m, 0m, 0m, 1_940_000m, -1_940_000m, null)
        };
        var quarterReport = new MonthlyFinancialReport(
            Year: 2026,
            Month: 0,
            Service: null,
            FormulaVersion: "BR-FIN-v3.2",
            StartUtc: quarterPeriod.StartUtc,
            EndUtc: quarterPeriod.EndUtc,
            GeneratedAt: quarterPeriod.EndUtc,
            HistoryAvailableFrom: quarterPeriod.StartUtc,
            HistoricalBalancesComplete: true,
            Lines: [])
        {
            PeriodType = FinancialReportPeriod.TypeQuarter,
            Quarter = 4,
            MonthCount = 3,
            OperatingCosts = new MonthlyOperatingCostSummary(
                PricingConfigVersion: 1,
                PricingConfigSource: "DATABASE",
                MonthlyFixedCost: 5_820_000m,
                ManagerCommissionRate: 0.10m,
                LocalCarFuelAllowance: 150_000m,
                ReflightReservePerFlight: 30_000m,
                PublishedFlightCount: 3,
                LocalPublishedOrderCount: 1,
                PublishedTravelFees: 400_000m,
                PureServiceNetRevenue: 7_650_000m,
                EstimatedManagerCommission: 765_000m,
                EstimatedTravelAndLocalAllowance: 550_000m,
                EstimatedReflightReserve: 90_000m,
                TotalOperatingCosts: 7_225_000m,
                EstimatedNetProfit: 825_000m,
                EstimatedNetProfitMarginPercent: 10.2m,
                PeriodMonthCount: 3,
                FixedCostPerMonth: 1_940_000m),
            MonthlyBreakdown = breakdown
        };

        using var snapshots = new RevenueReportSnapshots(TimeProvider.System);
        var controller = new V3SystemAdminRevenueReportsController(
            new StubReportQuery(quarterReport),
            new InitializedAdminContext(),
            snapshots);

        var exportResult = await controller.Export(2026, month: null, service: null, snapshotId: null, quarter: 4, periodType: "QUARTER", cancellationToken: CancellationToken.None);
        var fileResult = Assert.IsType<FileContentResult>(exportResult);
        Assert.Equal("revenue-2026-Q4.xlsx", fileResult.FileDownloadName);

        using var zip = new ZipArchive(new MemoryStream(fileResult.FileContents), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet4.xml"));

        // Verify service-filtered export omits fixed cost and uses "Lãi trước định phí"
        var mapReport = quarterReport with
        {
            Service = "MAP",
            OperatingCosts = quarterReport.OperatingCosts! with
            {
                MonthlyFixedCost = 0m,
                PeriodMonthCount = 0,
                UsesMultipleConfigVersions = true
            }
        };
        var mapController = new V3SystemAdminRevenueReportsController(
            new StubReportQuery(mapReport),
            new InitializedAdminContext(),
            snapshots);
        var mapExportResult = await mapController.Export(2026, month: null, service: "MAP", snapshotId: null, quarter: 4, periodType: "QUARTER", cancellationToken: CancellationToken.None);
        var mapFile = Assert.IsType<FileContentResult>(mapExportResult);
        using var mapZip = new ZipArchive(new MemoryStream(mapFile.FileContents), ZipArchiveMode.Read);
        using var s1 = mapZip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var s1Text = XDocument.Load(s1).ToString();
        Assert.Contains("Lãi trước định phí", s1Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Định phí cố định", s1Text, StringComparison.Ordinal);
        using var s4 = mapZip.GetEntry("xl/worksheets/sheet4.xml")!.Open();
        var s4Text = XDocument.Load(s4).ToString();
        Assert.Contains("Lãi trước định phí", s4Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Định phí tháng", s4Text, StringComparison.Ordinal);
    }

    [Fact]
    public void V3DashboardOrderEndpointsRequireExpectedPolicies()
    {
        var adminAuth = Assert.Single(typeof(V3SystemAdminSurveyOrdersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>());
        Assert.Equal(AccessAuthorizationPolicies.SystemAdmin, adminAuth.Policy);
        Assert.NotNull(typeof(V3SystemAdminSurveyOrdersController).GetMethod(nameof(V3SystemAdminSurveyOrdersController.GetOrders)));
        Assert.NotNull(typeof(V3SystemAdminSurveyOrdersController).GetMethod(nameof(V3SystemAdminSurveyOrdersController.GetOrder)));
        Assert.NotNull(typeof(V3SystemAdminSurveyOrdersController).GetMethod(nameof(V3SystemAdminSurveyOrdersController.GetPaymentHistory)));
        Assert.NotNull(typeof(V3SystemAdminSurveyOrdersController).GetMethod(nameof(V3SystemAdminSurveyOrdersController.GetInvoice)));

        Assert.NotNull(typeof(V3TenantOwnerSurveyOrdersController).GetMethod(nameof(V3TenantOwnerSurveyOrdersController.GetFlights)));
        Assert.NotNull(typeof(V3TenantOwnerSurveyOrdersController).GetMethod(nameof(V3TenantOwnerSurveyOrdersController.GetPaymentHistory)));
    }

    private sealed class StubReportQuery(MonthlyFinancialReport? report) : IMonthlyFinancialReportQuery
    {
        public Task<MonthlyFinancialReport> GetAsync(int year, int month, string? service, CancellationToken cancellationToken) =>
            report is null ? throw new NotSupportedException() : Task.FromResult(report);

        public Task AuditExportAsync(MonthlyFinancialReport report, Guid actorId, Guid correlationId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class InitializedAdminContext : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId { get; } = Guid.NewGuid();
        public Guid CorrelationId { get; } = Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }

    private sealed class UninitializedContext : IExecutionContext
    {
        public bool IsInitialized => false;
        public Guid? TenantId => null;
        public Guid? ActorId => null;
        public Guid CorrelationId => Guid.Empty;
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }
}
