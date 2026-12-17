using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Catalogue.GetPublicCatalogueV3;

public sealed record GetPublicCatalogueV3Query : IRequest<Result<PublicCatalogueV3Response?>>;

public sealed record PublicCatalogueV3Response(
    DateTimeOffset EvaluatedAt,
    bool IsBookable,
    PublicPolicySummaryResponse PolicySummary,
    PublicSharedDepositResponse SharedDeposit,
    IReadOnlyList<PublicServiceItemResponse> Services,
    PublicPricingConfigSummaryResponse? PricingConfig = null);

public sealed record PublicPolicySummaryResponse(
    Guid BundleVersionId,
    int BundleVersionNumber,
    string PolicyFingerprint,
    string PricingCurrency,
    int ClaimWindowDays,
    string ClaimTimeZoneId,
    bool ExcludeNoticeDate,
    bool RefundableBeforeCapture,
    bool RetainDepositAfterCapture,
    int AllowedFreeNoShowReschedules,
    int OwnerCancellationCutoffHours,
    int? HealthClaimWindowDays = null,
    int? MapClaimWindowDays = null,
    int? RawImageRetentionDays = null,
    int? ReflightScheduleWindowDays = null);

/// <summary>
/// Deprecated cho hiển thị UI V3: DepositPolicyId &amp; VersionNumber phản ánh bảng DepositPolicy cũ;
/// Amount chỉ là mức cọc sàn MAP tối thiểu chưa gồm phí di chuyển T(d).
/// FE hiển thị số cọc cuối cùng đã gồm phí di chuyển từ POST /api/v3/catalog/pricing-estimate.
/// </summary>
public sealed record PublicSharedDepositResponse(
    Guid DepositPolicyId,
    int VersionNumber,
    decimal Amount,
    string Currency);

public sealed record PublicServiceItemResponse(
    Guid SurveyServiceId,
    string Code,
    Guid RevisionId,
    int RevisionVersionNumber,
    string Name,
    string Description,
    bool MapsPoles,
    bool ScreensDisease,
    Guid PriceVersionId,
    int PriceVersionNumber,
    decimal PricePerPole,
    string Currency,
    IReadOnlyList<string> PreliminaryLimitations,
    decimal? MappingPricePerPole = null,
    decimal? PlantHealthPricePerPole = null,
    decimal? MinimumTripFee = null,
    decimal? DepositFloorPart = null);

public sealed record PublicPricingConfigSummaryResponse(
    Guid? ConfigId,
    int VersionNumber,
    string Source,
    double HubLatitude,
    double HubLongitude,
    decimal PricePerPolePerService,
    decimal MinTripFeeMap,
    decimal MinTripFeeCombo,
    decimal DepositRateOnFloor,
    decimal FreeRadiusKm,
    decimal TravelRatePerKm,
    decimal LongDistanceThresholdKm,
    decimal LongDistanceSurcharge,
    decimal MaxServiceRadiusKm,
    int CancellationCutoffHours,
    int HealthClaimWindowDays,
    int MapClaimWindowDays,
    int RawImageRetentionDays,
    int ReflightScheduleWindowDays,
    string Currency,
    string TaxAndPaymentNote);
