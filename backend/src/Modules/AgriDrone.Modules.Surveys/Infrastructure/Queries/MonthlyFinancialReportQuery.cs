using System.Data;
using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.Modules.Surveys.Application.Features.Reports;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence;
using AgriDrone.SharedInfrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Infrastructure.Queries;

internal sealed class MonthlyFinancialReportQuery(
    SurveysDbContext db,
    IAuditWriter audit,
    IOptions<SurveyPricingEstimateOptions>? fallbackPricingOptions = null) : IMonthlyFinancialReportQuery
{
    public Task<MonthlyFinancialReport> GetAsync(int year, int month, string? service, CancellationToken cancellationToken) =>
        GetByPeriodAsync(FinancialReportPeriod.Create(year, month), service, cancellationToken);

    public async Task<MonthlyFinancialReport> GetByPeriodAsync(
        FinancialReportPeriod period,
        string? service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(period);
        var now = DateTimeOffset.UtcNow;
        var cutoff = period.EndUtc < now ? period.EndUtc : now;
        var activityPeriod = period with { EndUtc = cutoff };
        var connection = db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                WITH legacy_orders AS (
                    SELECT id, tenant_id, farm_id, original_final_price, status,
                        booked_mapping_price_per_pole IS NOT NULL AND booked_plant_health_price_per_pole IS NOT NULL AS is_combo
                    FROM survey.survey_orders
                    WHERE scope = 'LEGACY' AND post_flight_settlement AND booked_service_type = 'PLANT_HEALTH'
                )
                SELECT h.sequence, h.source, h.source_id, h.order_id, h.recorded_at,
                    (CASE
                        WHEN h.source = 'survey_orders' THEN
                            h.data
                            || CASE WHEN legacy.is_combo THEN '{"booked_service_code":"COMBO"}'::jsonb ELSE '{}'::jsonb END
                            || jsonb_strip_nulls(jsonb_build_object(
                                'owner_name', COALESCE(owner_u.full_name, sr.applicant_name, t.name),
                                'request_kind', sr.kind::text,
                                'farm_name', f.name,
                                'farm_code', f.code,
                                'service_name', ss.name,
                                'verified_billable_pole_count', o.verified_billable_pole_count,
                                'current_invoice_revision_id', COALESCE(rel.invoice_id, o.current_invoice_revision_id),
                                'invoice_verified_billable_pole_count', inv.verified_billable_pole_count,
                                'invoice_plant_health_pole_count', inv.plant_health_pole_count,
                                'invoice_travel_fee', inv.travel_fee))
                        WHEN h.source = 'order_commercial_snapshots' THEN
                            h.data || jsonb_strip_nulls(jsonb_build_object(
                                'price_per_pole', cs.price_per_pole,
                                'mapping_price_per_pole', cs.mapping_price_per_pole,
                                'plant_health_price_per_pole', cs.plant_health_price_per_pole,
                                'travel_fee', cs.travel_fee,
                                'distance_km', cs.distance_km))
                        WHEN h.source = 'survey_funding_reversals' THEN
                            h.data || jsonb_strip_nulls(jsonb_build_object(
                                'cash_amount', rv.cash_amount,
                                'funding_receipt_id', rv.funding_receipt_id))
                        WHEN h.source = 'survey_funding_receipts' THEN
                            h.data || jsonb_strip_nulls(jsonb_build_object(
                                'requires_reconciliation', rc.requires_reconciliation))
                        ELSE h.data
                    END)::text,
                    h.is_deleted, c.started_at
                FROM survey.financial_report_coverage c
                LEFT JOIN survey.financial_report_history h ON h.recorded_at < @cutoff OR (
                    h.source IN ('original_service_publication','survey_funding_receipts','survey_payments',
                        'survey_refund_obligations','quality_refund_cases','survey_funding_reversals','cancellation_retentions')
                    AND COALESCE(h.data->>'published_at', h.data->>'received_at', h.data->>'confirmed_at',
                        h.data->>'completed_at', h.data->>'transferred_at', h.data->>'occurred_at',
                        h.data->>'recorded_at')::timestamptz < @cutoff)
                LEFT JOIN legacy_orders legacy ON h.source = 'survey_orders' AND legacy.id = h.order_id
                LEFT JOIN survey.survey_orders o ON h.source = 'survey_orders' AND o.id = h.order_id
                LEFT JOIN identity.tenants t ON h.source = 'survey_orders' AND t.id = o.tenant_id
                LEFT JOIN identity.tenant_memberships tm
                    ON h.source = 'survey_orders'
                    AND tm.tenant_id = o.tenant_id
                    AND tm.role = 'OWNER'::system.tenant_member_role
                    AND tm.status = 'ACTIVE'::system.general_status
                LEFT JOIN identity.users owner_u ON owner_u.id = tm.user_id
                LEFT JOIN farm.farms f ON f.id = o.farm_id AND f.tenant_id = o.tenant_id
                LEFT JOIN survey.survey_requests sr ON h.source = 'survey_orders' AND sr.id = o.survey_request_id
                LEFT JOIN survey.survey_services ss ON h.source = 'survey_orders' AND ss.id = o.survey_service_id
                LEFT JOIN survey.order_commercial_snapshots cs
                    ON h.source = 'order_commercial_snapshots' AND cs.survey_order_id = h.order_id
                LEFT JOIN survey.survey_funding_reversals rv
                    ON h.source = 'survey_funding_reversals' AND rv.id = h.source_id
                LEFT JOIN survey.survey_funding_receipts rc
                    ON h.source = 'survey_funding_receipts' AND rc.id = h.source_id
                LEFT JOIN survey.v3_survey_releases rel
                    ON h.source = 'survey_orders' AND rel.survey_order_id = h.order_id
                LEFT JOIN survey.survey_invoice_revisions inv
                    ON h.source = 'survey_orders'
                    AND inv.id = COALESCE(rel.invoice_id, o.current_invoice_revision_id)
                WHERE c.id = 1

                UNION ALL

                -- Legacy Plant Health can publish before final pricing. Use its immutable publication and original invoice.
                SELECT 0::bigint, 'legacy_service_publication', p.id, legacy.id, p.published_at,
                    jsonb_build_object('published_at', p.published_at, 'amount', legacy.original_final_price)::text,
                    FALSE, c.started_at
                FROM survey.financial_report_coverage c
                CROSS JOIN legacy_orders legacy
                JOIN survey.survey_results r ON r.survey_order_id = legacy.id
                    AND r.tenant_id = legacy.tenant_id AND r.farm_id = legacy.farm_id
                JOIN survey.plant_health_publications p ON p.survey_result_id = r.id
                    AND p.tenant_id = legacy.tenant_id AND p.farm_id = legacy.farm_id
                WHERE c.id = 1 AND legacy.status = 'COMPLETED' AND legacy.original_final_price > 0
                    AND p.published_at < @cutoff
                ORDER BY 1
                """;
            var parameter = command.CreateParameter();
            parameter.ParameterName = "cutoff"; parameter.Value = cutoff.UtcDateTime;
            command.Parameters.Add(parameter);
            var rows = new List<FinancialHistoryRow>();
            DateTimeOffset? coverage = null;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    coverage = reader.GetFieldValue<DateTimeOffset>(7);
                    if (reader.IsDBNull(0)) continue;
                    using var document = JsonDocument.Parse(reader.GetString(5));
                    rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetGuid(2), reader.GetGuid(3),
                        reader.GetFieldValue<DateTimeOffset>(4), document.RootElement.Clone(), reader.GetBoolean(6)));
                }
            }
            var available = coverage ?? throw new InvalidOperationException("Financial report coverage is not initialized.");
            var groupedRows = rows.GroupBy(x => x.OrderId).Select(g => g.ToArray()).ToArray();
            var lines = groupedRows
                .Select(group => FinancialReportCalculator.Calculate(group, activityPeriod, available))
                .Where(x => x is not null).Select(x => x!)
                .Where(x => (service is null || x.Service == service) && x.IsRelevantToPeriod)
                .OrderBy(x => x.OrderNumber, StringComparer.Ordinal).ThenBy(x => x.OrderId).ToArray();
            var report = new MonthlyFinancialReport(
                period.Year,
                period.Month ?? 0,
                service,
                "BR-FIN-v3.3",
                period.StartUtc,
                period.EndUtc,
                now,
                available,
                period.StartUtc >= available && lines.All(x => !x.NeedsReconciliation),
                lines)
            {
                PeriodType = period.PeriodType,
                Quarter = period.Quarter,
                MonthCount = period.MonthCount
            };
            return await AttachOperatingCostsAndBreakdownAsync(report, groupedRows, period, now, available, service, cancellationToken);
        }
        finally { if (close) await connection.CloseAsync(); }
    }

    private async Task<MonthlyFinancialReport> AttachOperatingCostsAndBreakdownAsync(
        MonthlyFinancialReport report,
        IReadOnlyList<FinancialHistoryRow[]> groupedRows,
        FinancialReportPeriod period,
        DateTimeOffset now,
        DateTimeOffset coverage,
        string? service,
        CancellationToken cancellationToken)
    {
        var fallbackOptions = fallbackPricingOptions?.Value ?? new SurveyPricingEstimateOptions();
        var allConfigs = await db.SurveyPricingConfigs
            .AsNoTracking()
            .OrderBy(x => x.VersionNumber)
            .ToListAsync(cancellationToken);

        var configHistory = allConfigs
            .Select(c => new FinancialReportCalculator.PricingConfigHistoryEntry(
                c.VersionNumber,
                "DATABASE",
                c.EffectiveFrom,
                SurveyPricingConfigResponse.ToEstimateOptions(c)))
            .ToArray();

        var (operatingCosts, monthlyBreakdown, enrichedLines) = FinancialReportCalculator.CalculatePeriodOperatingCostsAndBreakdownWithOrders(
            groupedRows,
            period,
            now,
            coverage,
            service,
            configHistory,
            fallbackOptions,
            report.Lines);

        return report with
        {
            Lines = enrichedLines,
            OperatingCosts = operatingCosts,
            MonthlyBreakdown = monthlyBreakdown
        };
    }

    public async Task AuditExportAsync(MonthlyFinancialReport report, Guid actorId, Guid correlationId, CancellationToken cancellationToken)
    {
        using var data = JsonSerializer.SerializeToDocument(new { report.Year, report.Month, report.PeriodType, report.Quarter,
            report.Service, report.SnapshotId,
            report.FormulaVersion, report.ReportFingerprint, report.AsOfUtc, report.GeneratedAt,
            report.HistoricalBalancesComplete, report.PublishedServiceValue, report.NetRevenue,
            report.NetServiceRevenue, report.NetCash,
            TotalOperatingCosts = report.OperatingCosts?.TotalOperatingCosts,
            EstimatedNetProfit = report.OperatingCosts?.EstimatedNetProfit });
        audit.AddSystemAdminAction(db, actorId, correlationId, "MonthlyFinancialReport", Guid.NewGuid(),
            "Export", null, data, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
    }
}
