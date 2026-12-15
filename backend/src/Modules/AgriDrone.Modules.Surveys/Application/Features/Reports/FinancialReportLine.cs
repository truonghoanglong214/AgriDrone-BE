namespace AgriDrone.Modules.Surveys.Application.Features.Reports;

public sealed record FinancialReportLine(
    Guid OrderId, string OrderNumber, string Service, decimal PublishedServiceValue,
    decimal ServiceRefunds, decimal CashReceipts, decimal CashRefunds, decimal DepositsHeld,
    decimal RefundableExcess, decimal RefundPayable, decimal CancellationRetention,
    decimal OutstandingBalance, decimal PendingPayments, bool PublishedInPeriod, bool Unpriced, bool NeedsReconciliation)
{
    public string OwnerName { get; init; } = string.Empty;
    public string? RequestKind { get; init; }
    public string FarmName { get; init; } = string.Empty;
    public string? FarmCode { get; init; }
    public DateTimeOffset? OrderCreatedAt { get; init; }
    public bool IsLegacy { get; init; }
    public string ServiceName { get; init; } = string.Empty;
    public decimal? PricePerPole { get; init; }
    public decimal? MappingPricePerPole { get; init; }
    public decimal? PlantHealthPricePerPole { get; init; }
    public int? MappingPoleCount { get; init; }
    public int? PlantHealthPoleCount { get; init; }
    public decimal? MappingSubtotal { get; init; }
    public decimal? PlantHealthSubtotal { get; init; }
    public decimal TravelFee { get; init; }
    public decimal? DistanceKm { get; init; }
    public decimal OverpaymentRefunds { get; init; }
    public decimal CancellationRefunds { get; init; }
    public decimal ServiceFailureRefunds { get; init; }
    public decimal ComplaintRefunds { get; init; }
    public decimal UnclassifiedRefunds { get; init; }
    /// <summary>Các khoản hoàn làm giảm doanh thu dịch vụ (khiếu nại chất lượng &amp; khoản hoàn chưa phân loại).</summary>
    public decimal CompletedRefunds => ComplaintRefunds + UnclassifiedRefunds;
    public decimal FundingReversals =>
        CashRefunds - CompletedRefunds - OverpaymentRefunds - CancellationRefunds - ServiceFailureRefunds;
    public decimal NetRevenue => PublishedServiceValue - CompletedRefunds;
}
