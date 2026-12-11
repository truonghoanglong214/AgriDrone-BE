namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;

public sealed class SurveyPricingEstimateOptions
{
    public const string SectionName = "SurveyPricing";

    /// <summary>Vĩ độ trạm xuất phát mặc định (TP.HCM).</summary>
    public double HubLatitude { get; set; } = 10.7769;

    /// <summary>Kinh độ trạm xuất phát mặc định (TP.HCM).</summary>
    public double HubLongitude { get; set; } = 106.7009;

    /// <summary>Đơn giá bán đồng giá / 1 trụ / 1 lượt dịch vụ (VNĐ).</summary>
    public decimal PricePerPole { get; set; } = 8_500m;

    /// <summary>Phí sàn tối thiểu cho gói MAP (1 lượt bay, VNĐ).</summary>
    public decimal MinTripFeeMap { get; set; } = 2_260_000m;

    /// <summary>Phí sàn tối thiểu cho gói COMBO (2 lượt bay, VNĐ).</summary>
    public decimal MinTripFeeCombo { get; set; } = 4_520_000m;

    /// <summary>Bán kính miễn phí di chuyển nội khu (km 1 chiều).</summary>
    public decimal FreeRadiusKm { get; set; } = 20m;

    /// <summary>Đơn giá phí di chuyển ô tô vượt bán kính nội khu (1 chiều, VNĐ/km — đã gồm xe và công lái).</summary>
    public decimal TravelRatePerKm { get; set; } = 10_000m;

    /// <summary>Ngưỡng khoảng cách 1 chiều áp phụ phí công tác xa (km).</summary>
    public decimal LongDistanceThresholdKm { get; set; } = 150m;

    /// <summary>Phụ phí công tác xa / ăn ở qua đêm mặc định (VNĐ).</summary>
    public decimal LongDistanceSurcharge { get; set; } = 400_000m;

    /// <summary>Bán kính phục vụ tự động tối đa từ 1 trạm (km 1 chiều).</summary>
    public decimal MaxServiceRadiusKm { get; set; } = 400m;

    /// <summary>Tỷ lệ cọc trên Phí sàn gói dịch vụ (0.30 = 30%).</summary>
    public decimal DepositRateOnFloor { get; set; } = 0.30m;

    /// <summary>Tỷ lệ tiền công Manager trên Phí dịch vụ thuần (0.10 = 10%).</summary>
    public decimal ManagerCommissionRate { get; set; } = 0.10m;

    /// <summary>Mức hoàn ứng xăng ô tô nội khu (d <= FreeRadiusKm, VNĐ).</summary>
    public decimal LocalCarFuelAllowance { get; set; } = 150_000m;

    /// <summary>Hạn chót hủy đơn hoàn T trước lịch bay (giờ).</summary>
    public int CancellationCutoffHours { get; set; } = 24;

    /// <summary>Thời hạn tiếp nhận khiếu nại Khảo sát sức khỏe (ngày — mặc định đồng nhất 7 ngày, Admin cấu hình động trên UI).</summary>
    public int HealthClaimWindowDays { get; set; } = 7;

    /// <summary>Thời hạn tiếp nhận khiếu nại Bản đồ MAP (ngày — mặc định đồng nhất 7 ngày, Admin cấu hình động trên UI).</summary>
    public int MapClaimWindowDays { get; set; } = 7;

    /// <summary>Thời hạn xếp lịch bay lại sau khi xác nhận (ngày).</summary>
    public int ReflightScheduleWindowDays { get; set; } = 7;

    /// <summary>Định phí cố định hàng tháng cho Dashboard lãi/lỗ (VNĐ).</summary>
    public decimal MonthlyFixedCost { get; set; } = 1_940_000m;

    /// <summary>Quỹ dự phòng bay lại / 1 lượt bay (VNĐ).</summary>
    public decimal ReflightReservePerFlight { get; set; } = 30_000m;

    public int RawImageRetentionDays => Math.Max(HealthClaimWindowDays, MapClaimWindowDays);
}

