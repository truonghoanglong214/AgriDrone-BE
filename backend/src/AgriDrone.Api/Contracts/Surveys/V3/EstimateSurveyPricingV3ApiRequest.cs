using System.ComponentModel.DataAnnotations;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;

namespace AgriDrone.Api.Contracts.Surveys.V3;

public sealed record EstimateSurveyPricingV3ApiRequest(
    [param: Required]
    SurveyPricingPackageKind PackageKind,
    [param: Required, Range(-90.0, 90.0)]
    double DestinationLatitude,
    [param: Required, Range(-180.0, 180.0)]
    double DestinationLongitude,
    [param: Range(1, 1_000_000)]
    int? EstimatedPoleCount = null);

public sealed record AdminEstimateSurveyPricingV3ApiRequest(
    [param: Required]
    SurveyPricingPackageKind PackageKind,
    [param: Required, Range(-90.0, 90.0)]
    double DestinationLatitude,
    [param: Required, Range(-180.0, 180.0)]
    double DestinationLongitude,
    [param: Range(1, 1_000_000)]
    int? EstimatedPoleCount = null,
    [param: Range(typeof(decimal), "0", "5000")]
    decimal? OverrideDistanceKm = null,
    [param: Range(typeof(decimal), "0", "50000000")]
    decimal? OverrideLongDistanceSurcharge = null);

public sealed record PublicSurveyPricingEstimateApiResponse(
    SurveyPricingPackageKind PackageKind,
    decimal DistanceKm,
    string DistanceSource,
    int? EstimatedDriveDurationMinutes,
    bool IsServiceable,
    string? OutOfRangeMessage,
    decimal PricePerPolePerService,
    decimal MinimumTripFee,
    decimal? TravelFee,
    decimal? DepositServicePart,
    decimal? DepositAmount,
    int? EstimatedPoleCount,
    decimal? EstimatedServiceFee,
    decimal? EstimatedTotalInvoice,
    decimal? EstimatedRemainingBalance,
    string Currency,
    string TaxAndPaymentNote);

/// <summary>API 1: Cập nhật nhóm Giá dịch vụ và Tiền cọc.</summary>
public sealed record UpdateServicePricingConfigApiRequest(
    [param: Required, Range(typeof(decimal), "1", "100000000")]
    decimal PricePerPole,
    [param: Required, Range(typeof(decimal), "1", "1000000000")]
    decimal MinTripFeeMap,
    [param: Required, Range(typeof(decimal), "1", "1000000000")]
    decimal MinTripFeeCombo,
    [param: Required, Range(typeof(decimal), "0.01", "1")]
    decimal DepositRateOnFloor,
    [param: Required, StringLength(100, MinimumLength = 1)]
    string ReasonCode,
    int? ExpectedLatestVersion = null,
    [param: StringLength(500)]
    string? EvidenceReference = null);

/// <summary>API 2: Cập nhật nhóm Trạm xuất phát và Phí di chuyển ô tô.</summary>
public sealed record UpdateTravelPricingConfigApiRequest(
    [param: Required, Range(-90.0, 90.0)]
    double HubLatitude,
    [param: Required, Range(-180.0, 180.0)]
    double HubLongitude,
    [param: Required, Range(typeof(decimal), "0", "1000")]
    decimal FreeRadiusKm,
    [param: Required, Range(typeof(decimal), "0", "10000000")]
    decimal TravelRatePerKm,
    [param: Required, Range(typeof(decimal), "0", "5000")]
    decimal LongDistanceThresholdKm,
    [param: Required, Range(typeof(decimal), "0", "50000000")]
    decimal LongDistanceSurcharge,
    [param: Required, Range(typeof(decimal), "0", "5000")]
    decimal MaxServiceRadiusKm,
    [param: Required, StringLength(100, MinimumLength = 1)]
    string ReasonCode,
    int? ExpectedLatestVersion = null,
    [param: StringLength(500)]
    string? EvidenceReference = null);

/// <summary>API 3: Cập nhật nhóm Thời hạn hủy, khiếu nại và bay lại.</summary>
public sealed record UpdateOperationalWindowsConfigApiRequest(
    [param: Required, Range(0, 168)]
    int CancellationCutoffHours,
    [param: Required, Range(1, 365)]
    int HealthClaimWindowDays,
    [param: Required, Range(1, 365)]
    int MapClaimWindowDays,
    [param: Required, Range(1, 90)]
    int ReflightScheduleWindowDays,
    [param: Required, StringLength(100, MinimumLength = 1)]
    string ReasonCode,
    int? ExpectedLatestVersion = null,
    [param: StringLength(500)]
    string? EvidenceReference = null);

/// <summary>API 4: Cập nhật nhóm Chi phí nội bộ và Hoa hồng Manager.</summary>
public sealed record UpdateOperatingCostsConfigApiRequest(
    [param: Required, Range(typeof(decimal), "0", "1")]
    decimal ManagerCommissionRate,
    [param: Required, Range(typeof(decimal), "0", "50000000")]
    decimal LocalCarFuelAllowance,
    [param: Required, Range(typeof(decimal), "0", "1000000000")]
    decimal MonthlyFixedCost,
    [param: Required, Range(typeof(decimal), "0", "50000000")]
    decimal ReflightReservePerFlight,
    [param: Required, StringLength(100, MinimumLength = 1)]
    string ReasonCode,
    int? ExpectedLatestVersion = null,
    [param: StringLength(500)]
    string? EvidenceReference = null);

/// <summary>B1: SystemAdmin điều chỉnh tay khoảng cách hoặc phụ phí xa trên một yêu cầu khảo sát thật trước khi duyệt.</summary>
public sealed record OverrideSurveyRequestPricingApiRequest(
    [param: Required, Range(typeof(decimal), "0", "5000")]
    decimal OverrideDistanceKm,
    [param: Range(typeof(decimal), "0", "50000000")]
    decimal? OverrideLongDistanceSurcharge,
    [param: Required]
    uint? ExpectedVersion,
    [param: Required, StringLength(500, MinimumLength = 1)]
    string Reason,
    [param: StringLength(500)]
    string? EvidenceReference = null);
