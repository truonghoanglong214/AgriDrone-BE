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
    /// <summary>Thời điểm công bố kết quả (ghi nhận doanh thu) của đơn, nếu đã công bố.</summary>
    public DateTimeOffset? PublishedAt { get; init; }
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
    /// <summary>Đơn có phát sinh giao dịch tài chính trong kỳ báo cáo (công bố kết quả, thu tiền, hoàn tiền, hoặc giữ phí hủy).</summary>
    public bool HasPeriodActivity =>
        PublishedInPeriod
        || PublishedServiceValue != 0m
        || ServiceRefunds != 0m
        || CompletedRefunds != 0m
        || CashReceipts != 0m
        || CashRefunds != 0m
        || CancellationRetention != 0m;
    /// <summary>Đơn còn số dư, nghĩa vụ tài chính mở hoặc trạng thái cần theo dõi tính đến cuối kỳ.</summary>
    public bool HasOpenBalanceOrFlags =>
        DepositsHeld != 0m
        || OutstandingBalance != 0m
        || RefundPayable != 0m
        || RefundableExcess != 0m
        || PendingPayments != 0m
        || Unpriced
        || NeedsReconciliation;
    /// <summary>Đơn liên quan đến kỳ báo cáo (có phát sinh trong kỳ hoặc còn số dư/nghĩa vụ tính đến cuối kỳ).</summary>
    public bool IsRelevantToPeriod => HasPeriodActivity || HasOpenBalanceOrFlags;
}
