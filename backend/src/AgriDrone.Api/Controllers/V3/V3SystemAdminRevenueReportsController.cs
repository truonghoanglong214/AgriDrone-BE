using AgriDrone.Modules.Surveys.Application.Features.Reports;
using AgriDrone.Api.Reporting;
using AgriDrone.SharedInfrastructure.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace AgriDrone.Api.Controllers.V3;

[ApiController]
[Route("api/v3/system-admin/reports/revenue")]
[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class V3SystemAdminRevenueReportsController(
    IMonthlyFinancialReportQuery reports,
    IExecutionContext executionContext,
    RevenueReportSnapshots snapshots) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] int year,
        [FromQuery] int? month = null,
        [FromQuery] string? service = null,
        [FromQuery] int? quarter = null,
        [FromQuery] string? periodType = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedService = Normalize(service);
        if (!ValidService(normalizedService) ||
            !FinancialReportPeriod.TryResolve(year, month, quarter, periodType, out var period))
        {
            return BadRequest("Invalid year/month/quarter/periodType/service filter.");
        }

        if (!executionContext.IsInitialized || executionContext.ActorId is not Guid actor || actor == Guid.Empty)
        {
            return Forbid();
        }

        var report = await reports.GetByPeriodAsync(period!, normalizedService, cancellationToken);
        return Ok(snapshots.Save(actor, report));
    }

    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] int year,
        [FromQuery] int? month = null,
        [FromQuery] string? service = null,
        [FromQuery] Guid? snapshotId = null,
        [FromQuery] int? quarter = null,
        [FromQuery] string? periodType = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedService = Normalize(service);
        if (!ValidService(normalizedService) ||
            !FinancialReportPeriod.TryResolve(year, month, quarter, periodType, out var period))
        {
            return BadRequest("Invalid year/month/quarter/periodType/service filter.");
        }

        if (!executionContext.IsInitialized || executionContext.ActorId is not Guid actor || actor == Guid.Empty || executionContext.CorrelationId == Guid.Empty)
        {
            return Forbid();
        }

        var report = snapshotId is Guid id
            ? snapshots.Find(actor, id)
            : await reports.GetByPeriodAsync(period!, normalizedService, cancellationToken);
        if (report is null ||
            report.Year != period!.Year ||
            !string.Equals(report.PeriodType, period.PeriodType, StringComparison.OrdinalIgnoreCase) ||
            report.Month != (period.Month ?? 0) ||
            report.Quarter != period.Quarter ||
            report.Service != normalizedService)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Bản báo cáo đang xem đã hết hiệu lực. Vui lòng tải lại báo cáo trước khi xuất Excel.");
        }

        var content = RevenueWorkbook.Create(report);
        await reports.AuditExportAsync(report, actor, executionContext.CorrelationId, cancellationToken);
        var fileName = period.PeriodType switch
        {
            FinancialReportPeriod.TypeQuarter => $"revenue-{period.Year:D4}-Q{period.Quarter}.xlsx",
            FinancialReportPeriod.TypeYear => $"revenue-{period.Year:D4}.xlsx",
            _ => $"revenue-{period.Year:D4}-{period.Month ?? 1:D2}.xlsx"
        };
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    private static string? Normalize(string? service) => string.IsNullOrWhiteSpace(service) ? null : service.Trim().ToUpperInvariant();
    private static bool ValidService(string? normalizedService) => normalizedService is null or "MAP" or "COMBO";
}
