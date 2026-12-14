namespace AgriDrone.Modules.Surveys.Application.Features.Reports;

public interface IMonthlyFinancialReportQuery
{
    Task<MonthlyFinancialReport> GetAsync(int year, int month, string? service, CancellationToken cancellationToken);

    Task<MonthlyFinancialReport> GetByPeriodAsync(
        FinancialReportPeriod period,
        string? service,
        CancellationToken cancellationToken) =>
        GetAsync(period.Year, period.Month ?? 1, service, cancellationToken);

    Task AuditExportAsync(MonthlyFinancialReport report, Guid actorId, Guid correlationId, CancellationToken cancellationToken);
}
