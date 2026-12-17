using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;

public sealed record SurveyPricingConfigResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    string ChangedSection,
    double HubLatitude,
    double HubLongitude,
    decimal PricePerPole,
    decimal MinTripFeeMap,
    decimal MinTripFeeCombo,
    decimal FreeRadiusKm,
    decimal TravelRatePerKm,
    decimal LongDistanceThresholdKm,
    decimal LongDistanceSurcharge,
    decimal MaxServiceRadiusKm,
    decimal DepositRateOnFloor,
    int CancellationCutoffHours,
    int HealthClaimWindowDays,
    int MapClaimWindowDays,
    int RawImageRetentionDays,
    int ReflightScheduleWindowDays,
    decimal ManagerCommissionRate,
    decimal LocalCarFuelAllowance,
    decimal MonthlyFixedCost,
    decimal ReflightReservePerFlight,
    string Currency,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    Guid? CreatedBy,
    string? CreatedByName,
    DateTimeOffset? CreatedAt,
    string? ReasonCode,
    string? EvidenceReference)
{
    public static SurveyPricingConfigResponse FromEntity(
        SurveyPricingConfig entity,
        string? createdByName = null) =>
        new(
            ConfigId: entity.Id,
            VersionNumber: entity.VersionNumber,
            Source: "DATABASE",
            ChangedSection: entity.ChangedSection,
            HubLatitude: entity.HubLatitude,
            HubLongitude: entity.HubLongitude,
            PricePerPole: entity.PricePerPole,
            MinTripFeeMap: entity.MinTripFeeMap,
            MinTripFeeCombo: entity.MinTripFeeCombo,
            FreeRadiusKm: entity.FreeRadiusKm,
            TravelRatePerKm: entity.TravelRatePerKm,
            LongDistanceThresholdKm: entity.LongDistanceThresholdKm,
            LongDistanceSurcharge: entity.LongDistanceSurcharge,
            MaxServiceRadiusKm: entity.MaxServiceRadiusKm,
            DepositRateOnFloor: entity.DepositRateOnFloor,
            CancellationCutoffHours: entity.CancellationCutoffHours,
            HealthClaimWindowDays: entity.HealthClaimWindowDays,
            MapClaimWindowDays: entity.MapClaimWindowDays,
            RawImageRetentionDays: entity.RawImageRetentionDays,
            ReflightScheduleWindowDays: entity.ReflightScheduleWindowDays,
            ManagerCommissionRate: entity.ManagerCommissionRate,
            LocalCarFuelAllowance: entity.LocalCarFuelAllowance,
            MonthlyFixedCost: entity.MonthlyFixedCost,
            ReflightReservePerFlight: entity.ReflightReservePerFlight,
            Currency: entity.Currency,
            EffectiveFrom: entity.EffectiveFrom,
            EffectiveTo: entity.EffectiveTo,
            CreatedBy: entity.CreatedBy,
            CreatedByName: createdByName,
            CreatedAt: entity.CreatedAt,
            ReasonCode: entity.ReasonCode,
            EvidenceReference: entity.EvidenceReference);

    public static SurveyPricingConfigResponse FromDefaults(SurveyPricingEstimateOptions defaults) =>
        new(
            ConfigId: null,
            VersionNumber: 0,
            Source: "DEFAULT_CONFIG",
            ChangedSection: SurveyPricingConfig.SectionAll,
            HubLatitude: defaults.HubLatitude,
            HubLongitude: defaults.HubLongitude,
            PricePerPole: defaults.PricePerPole,
            MinTripFeeMap: defaults.MinTripFeeMap,
            MinTripFeeCombo: defaults.MinTripFeeCombo,
            FreeRadiusKm: defaults.FreeRadiusKm,
            TravelRatePerKm: defaults.TravelRatePerKm,
            LongDistanceThresholdKm: defaults.LongDistanceThresholdKm,
            LongDistanceSurcharge: defaults.LongDistanceSurcharge,
            MaxServiceRadiusKm: defaults.MaxServiceRadiusKm,
            DepositRateOnFloor: defaults.DepositRateOnFloor,
            CancellationCutoffHours: defaults.CancellationCutoffHours,
            HealthClaimWindowDays: defaults.HealthClaimWindowDays,
            MapClaimWindowDays: defaults.MapClaimWindowDays,
            RawImageRetentionDays: defaults.RawImageRetentionDays,
            ReflightScheduleWindowDays: defaults.ReflightScheduleWindowDays,
            ManagerCommissionRate: defaults.ManagerCommissionRate,
            LocalCarFuelAllowance: defaults.LocalCarFuelAllowance,
            MonthlyFixedCost: defaults.MonthlyFixedCost,
            ReflightReservePerFlight: defaults.ReflightReservePerFlight,
            Currency: "VND",
            EffectiveFrom: null,
            EffectiveTo: null,
            CreatedBy: null,
            CreatedByName: null,
            CreatedAt: null,
            ReasonCode: null,
            EvidenceReference: null);

    public static SurveyPricingEstimateOptions ToEstimateOptions(SurveyPricingConfig entity) =>
        new()
        {
            HubLatitude = entity.HubLatitude,
            HubLongitude = entity.HubLongitude,
            PricePerPole = entity.PricePerPole,
            MinTripFeeMap = entity.MinTripFeeMap,
            MinTripFeeCombo = entity.MinTripFeeCombo,
            FreeRadiusKm = entity.FreeRadiusKm,
            TravelRatePerKm = entity.TravelRatePerKm,
            LongDistanceThresholdKm = entity.LongDistanceThresholdKm,
            LongDistanceSurcharge = entity.LongDistanceSurcharge,
            MaxServiceRadiusKm = entity.MaxServiceRadiusKm,
            DepositRateOnFloor = entity.DepositRateOnFloor,
            CancellationCutoffHours = entity.CancellationCutoffHours,
            HealthClaimWindowDays = entity.HealthClaimWindowDays,
            MapClaimWindowDays = entity.MapClaimWindowDays,
            ReflightScheduleWindowDays = entity.ReflightScheduleWindowDays,
            ManagerCommissionRate = entity.ManagerCommissionRate,
            LocalCarFuelAllowance = entity.LocalCarFuelAllowance,
            MonthlyFixedCost = entity.MonthlyFixedCost,
            ReflightReservePerFlight = entity.ReflightReservePerFlight
        };
}

/// <summary>Nhóm 1: Giá dịch vụ và tiền cọc (metadata là của lần sửa gần nhất nhóm này).</summary>
public sealed record ServicePricingSectionResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    decimal PricePerPole,
    decimal MinTripFeeMap,
    decimal MinTripFeeCombo,
    decimal DepositRateOnFloor,
    string Currency,
    DateTimeOffset? EffectiveFrom,
    string? ReasonCode,
    string? EvidenceReference)
{
    public static ServicePricingSectionResponse FromFull(
        SurveyPricingConfigResponse full,
        SurveyPricingConfig? sectionAudit = null) =>
        new(
            full.ConfigId,
            full.VersionNumber,
            full.Source,
            full.PricePerPole,
            full.MinTripFeeMap,
            full.MinTripFeeCombo,
            full.DepositRateOnFloor,
            full.Currency,
            sectionAudit?.EffectiveFrom,
            sectionAudit?.ReasonCode,
            sectionAudit?.EvidenceReference);
}

/// <summary>Nhóm 2: Trạm xuất phát và phí di chuyển ô tô (metadata là của lần sửa gần nhất nhóm này).</summary>
public sealed record TravelPricingSectionResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    double HubLatitude,
    double HubLongitude,
    decimal FreeRadiusKm,
    decimal TravelRatePerKm,
    decimal LongDistanceThresholdKm,
    decimal LongDistanceSurcharge,
    decimal MaxServiceRadiusKm,
    string Currency,
    DateTimeOffset? EffectiveFrom,
    string? ReasonCode,
    string? EvidenceReference)
{
    public static TravelPricingSectionResponse FromFull(
        SurveyPricingConfigResponse full,
        SurveyPricingConfig? sectionAudit = null) =>
        new(
            full.ConfigId,
            full.VersionNumber,
            full.Source,
            full.HubLatitude,
            full.HubLongitude,
            full.FreeRadiusKm,
            full.TravelRatePerKm,
            full.LongDistanceThresholdKm,
            full.LongDistanceSurcharge,
            full.MaxServiceRadiusKm,
            full.Currency,
            sectionAudit?.EffectiveFrom,
            sectionAudit?.ReasonCode,
            sectionAudit?.EvidenceReference);
}

/// <summary>Nhóm 3: Thời hạn hủy, khiếu nại, giữ ảnh gốc và bay lại (metadata là của lần sửa gần nhất nhóm này).</summary>
public sealed record OperationalWindowsSectionResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    int CancellationCutoffHours,
    int HealthClaimWindowDays,
    int MapClaimWindowDays,
    int RawImageRetentionDays,
    int ReflightScheduleWindowDays,
    DateTimeOffset? EffectiveFrom,
    string? ReasonCode,
    string? EvidenceReference)
{
    public static OperationalWindowsSectionResponse FromFull(
        SurveyPricingConfigResponse full,
        SurveyPricingConfig? sectionAudit = null) =>
        new(
            full.ConfigId,
            full.VersionNumber,
            full.Source,
            full.CancellationCutoffHours,
            full.HealthClaimWindowDays,
            full.MapClaimWindowDays,
            full.RawImageRetentionDays,
            full.ReflightScheduleWindowDays,
            sectionAudit?.EffectiveFrom,
            sectionAudit?.ReasonCode,
            sectionAudit?.EvidenceReference);
}

/// <summary>Nhóm 4: Chi phí nội bộ và hoa hồng Manager (metadata là của lần sửa gần nhất nhóm này).</summary>
public sealed record OperatingCostsSectionResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    decimal ManagerCommissionRate,
    decimal LocalCarFuelAllowance,
    decimal MonthlyFixedCost,
    decimal ReflightReservePerFlight,
    string Currency,
    DateTimeOffset? EffectiveFrom,
    string? ReasonCode,
    string? EvidenceReference)
{
    public static OperatingCostsSectionResponse FromFull(
        SurveyPricingConfigResponse full,
        SurveyPricingConfig? sectionAudit = null) =>
        new(
            full.ConfigId,
            full.VersionNumber,
            full.Source,
            full.ManagerCommissionRate,
            full.LocalCarFuelAllowance,
            full.MonthlyFixedCost,
            full.ReflightReservePerFlight,
            full.Currency,
            sectionAudit?.EffectiveFrom,
            sectionAudit?.ReasonCode,
            sectionAudit?.EvidenceReference);
}
