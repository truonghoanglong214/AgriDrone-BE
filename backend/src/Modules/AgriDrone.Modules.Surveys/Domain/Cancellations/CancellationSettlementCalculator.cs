namespace AgriDrone.Modules.Surveys.Domain;

public sealed record CancellationSettlementBreakdown(
    decimal RetainedAmount,
    decimal RefundAmount,
    bool AllowRefundBeforeCaptureOverride,
    bool AllowServiceFailureRefundOverride);

/// <summary>
/// Tính toán phân bổ giữ lại / hoàn trả tiền cọc khi hủy đơn V3 theo mô hình giá động:
/// - Chủ vườn hủy trước hạn chót (CustomerBeforeCapture): giữ 30% phí sàn (depositServicePart), hoàn 100% phí di chuyển T(d).
/// - Lỗi phía AgriDrone (ServiceFailure): hoàn 100% toàn bộ tiền cọc đã đóng (cả phí sàn lẫn T(d)).
/// - Hoãn vận hành bất khả kháng (OperationalPostponement): hoàn 100% nếu chính sách cho phép.
/// - Hủy sau hạn chót / No-show / Vi phạm khách hàng / Sau bay đạt chuẩn: giữ 100% tiền cọc, không hoàn.
/// - Đơn cũ không có depositServicePart: giữ nguyên hành vi cũ (giữ toàn bộ cọc).
/// </summary>
public static class CancellationSettlementCalculator
{
    public static CancellationSettlementBreakdown Calculate(
        CancellationDecisionKind decisionKind,
        decimal availableRefundCap,
        decimal pinnedDepositAmount,
        decimal? depositServicePart,
        bool policyOperationalPostponementRefundable)
    {
        var safeAvailable = Math.Max(0m, availableRefundCap);
        var fullRetain = Math.Min(pinnedDepositAmount, safeAvailable);

        if (!depositServicePart.HasValue || safeAvailable <= 0m)
        {
            return new CancellationSettlementBreakdown(
                RetainedAmount: fullRetain,
                RefundAmount: 0m,
                AllowRefundBeforeCaptureOverride: false,
                AllowServiceFailureRefundOverride: false);
        }

        switch (decisionKind)
        {
            case CancellationDecisionKind.CustomerBeforeCapture:
            {
                // Giữ tối đa 30% phí sàn (depositServicePart), phần còn lại (chính là T(d) đã đóng) hoàn 100%.
                var maxRetainedFloor = Math.Min(pinnedDepositAmount, Math.Max(0m, depositServicePart.Value));
                var retained = Math.Min(maxRetainedFloor, safeAvailable);
                var refund = safeAvailable - retained;
                return new CancellationSettlementBreakdown(
                    RetainedAmount: retained,
                    RefundAmount: refund,
                    AllowRefundBeforeCaptureOverride: refund > 0m,
                    AllowServiceFailureRefundOverride: false);
            }

            case CancellationDecisionKind.ServiceFailure:
            {
                // Lỗi phía AgriDrone: hoàn 100% toàn bộ cọc + T(d).
                return new CancellationSettlementBreakdown(
                    RetainedAmount: 0m,
                    RefundAmount: safeAvailable,
                    AllowRefundBeforeCaptureOverride: false,
                    AllowServiceFailureRefundOverride: safeAvailable > 0m);
            }

            case CancellationDecisionKind.OperationalPostponement when policyOperationalPostponementRefundable:
            {
                return new CancellationSettlementBreakdown(
                    RetainedAmount: 0m,
                    RefundAmount: safeAvailable,
                    AllowRefundBeforeCaptureOverride: false,
                    AllowServiceFailureRefundOverride: false);
            }

            default:
            {
                // CustomerViolation (hủy sau cutoff / no-show), CustomerAfterAcceptableCapture, v.v.: giữ toàn bộ cọc.
                return new CancellationSettlementBreakdown(
                    RetainedAmount: fullRetain,
                    RefundAmount: 0m,
                    AllowRefundBeforeCaptureOverride: false,
                    AllowServiceFailureRefundOverride: false);
            }
        }
    }
}
