using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Features.Requests.Common;

public sealed record SurveyRequestQuoteResponse(
    Guid BusinessPolicyVersionId,
    string PolicyFingerprint,
    Guid SurveyServiceRevisionId,
    int SurveyServiceRevisionVersion,
    Guid PriceVersionId,
    int PriceVersionNumber,
    decimal PricePerPole,
    string Currency,
    Guid DepositPolicyId,
    int DepositVersionNumber,
    decimal DepositAmount,
    int? EstimatedPoleCount,
    decimal? IndicativeTotalAmount,
    DateTimeOffset EvaluatedAt,
    Guid? PricingConfigId = null,
    int? PricingConfigVersion = null,
    decimal? DistanceKm = null,
    string? DistanceSource = null,
    decimal? MinimumTripFee = null,
    decimal? TravelFee = null,
    decimal? DepositServicePart = null,
    decimal? EstimatedServiceFee = null,
    string? OverrideReason = null,
    Guid? OverriddenBy = null,
    DateTimeOffset? OverriddenAt = null,
    uint? RequestVersion = null)
{
    public static SurveyRequestQuoteResponse FromSnapshot(
        SurveyRequestQuoteSnapshot snapshot,
        uint? requestVersion = null) =>
        new(
            snapshot.BusinessPolicyVersionId,
            snapshot.PolicyFingerprint,
            snapshot.SurveyServiceRevisionId,
            snapshot.SurveyServiceRevisionVersion,
            snapshot.PriceVersionId,
            snapshot.PriceVersionNumber,
            snapshot.PricePerPole,
            snapshot.Currency,
            snapshot.DepositPolicyId,
            snapshot.DepositVersionNumber,
            snapshot.DepositAmount,
            snapshot.EstimatedPoleCount,
            snapshot.IndicativeTotalAmount,
            snapshot.EvaluatedAt,
            snapshot.PricingConfigId,
            snapshot.PricingConfigVersion,
            snapshot.DistanceKm,
            snapshot.DistanceSource,
            snapshot.MinimumTripFee,
            snapshot.TravelFee,
            snapshot.DepositServicePart,
            snapshot.EstimatedServiceFee,
            snapshot.OverrideReason,
            snapshot.OverriddenBy,
            snapshot.OverriddenAt,
            requestVersion);
}
