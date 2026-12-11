using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AgriDrone.Database.Surveys;

public sealed class SurveyCommercialSnapshotResolver(
    SurveyApprovalDbContext context,
    TimeProvider timeProvider,
    IOptions<SurveyPricingEstimateOptions>? fallbackPricingOptions = null)
    : ISurveyCommercialSnapshotResolver
{
    public Task<Result<ResolvedSurveyCommercialSnapshot>> ResolveForApprovalAsync(
        Guid surveyServiceId,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default) =>
        ResolveForApprovalAsync(surveyServiceId, evaluatedAt, surveyRequestId: null, cancellationToken);

    public async Task<Result<ResolvedSurveyCommercialSnapshot>> ResolveForApprovalAsync(
        Guid surveyServiceId,
        DateTimeOffset evaluatedAt,
        Guid? surveyRequestId,
        CancellationToken cancellationToken = default)
    {
        context.EnsureApprovalTransaction();

        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock_shared({BusinessPolicyLockKeys.ActivationGuard})",
                cancellationToken);
        }

        // 1. Acquire FOR SHARE lock on active policy activation
        var activationLocked = await SurveyApprovalRowLock.ExistsAsync(
            context,
            """
            SELECT id
            FROM survey.business_policy_activation
            WHERE id = @activation_id
            FOR SHARE
            """,
            cancellationToken,
            SurveyApprovalRowLock.Id("activation_id", BusinessPolicyActivation.SingletonId));

        if (!activationLocked)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Active policy configuration pointer does not exist."));
        }

        // Policy eligibility must be evaluated with a server timestamp obtained
        // after the shared guard has been acquired. The caller-supplied value is
        // intentionally replaced so a long lock wait cannot backdate approval.
        evaluatedAt = timeProvider.GetUtcNow();

        // 2. Query BusinessPolicyActivation
        var activation = await context.BusinessPolicyActivations
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == BusinessPolicyActivation.SingletonId, cancellationToken);

        if (activation is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Active business policy activation record is missing."));
        }

        if (!activation.CaptureEnabled || !activation.ReleaseEnabled)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.ServiceUnavailable());
        }

        // 3. Query BusinessPolicyVersion
        var bundle = await context.BusinessPolicyVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == activation.ActiveBusinessPolicyVersionId, cancellationToken);

        if (bundle is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Active business policy version bundle is missing."));
        }

        if (bundle.EffectiveFrom > evaluatedAt || (bundle.EffectiveTo.HasValue && bundle.EffectiveTo.Value <= evaluatedAt))
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Active business policy version is not effective at the evaluation time."));
        }

        // 4. Query DepositPolicy
        var deposit = await context.SurveyDepositPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == bundle.SurveyDepositPolicyId, cancellationToken);

        if (deposit is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Survey deposit policy is missing."));
        }

        if (deposit.EffectiveFrom > evaluatedAt || (deposit.EffectiveTo.HasValue && deposit.EffectiveTo.Value <= evaluatedAt))
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Survey deposit policy is not effective at the evaluation time."));
        }

        // 5. Query ClaimPolicy
        var claim = await context.ClaimPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == bundle.ClaimPolicyId, cancellationToken);

        if (claim is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Claim policy is missing."));
        }

        if (claim.EffectiveFrom > evaluatedAt || (claim.EffectiveTo.HasValue && claim.EffectiveTo.Value <= evaluatedAt))
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Claim policy is not effective at the evaluation time."));
        }

        // 6. Query CancellationPolicy
        var cancellation = await context.CancellationPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == bundle.CancellationPolicyId, cancellationToken);

        if (cancellation is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Cancellation policy is missing."));
        }

        if (cancellation.EffectiveFrom > evaluatedAt || (cancellation.EffectiveTo.HasValue && cancellation.EffectiveTo.Value <= evaluatedAt))
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Cancellation policy is not effective at the evaluation time."));
        }

        // 7. Query SurveyService & Revision
        var service = await context.SurveyServices
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == surveyServiceId, cancellationToken);

        if (service is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.ServiceUnavailable());
        }

        var revision = await context.SurveyServiceRevisions
            .AsNoTracking()
            .Where(r => r.SurveyServiceId == surveyServiceId && bundle.ServiceRevisionIds.Contains(r.Id))
            .SingleOrDefaultAsync(cancellationToken);

        if (revision is null)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Service revision for the selected service is not pinned in the active bundle."));
        }

        if (revision.EffectiveFrom > evaluatedAt || (revision.EffectiveTo.HasValue && revision.EffectiveTo.Value <= evaluatedAt))
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Service revision is not effective at the evaluation time."));
        }

        // 8. Query effective price for the service
        var price = await context.SurveyServicePrices
            .AsNoTracking()
            .Where(p => p.SurveyServiceId == surveyServiceId &&
                        p.EffectiveFrom <= evaluatedAt &&
                        (p.EffectiveTo == null || p.EffectiveTo > evaluatedAt))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

        if (price is null || !price.PricePerPole.HasValue || price.PricePerPole.Value.Amount <= 0)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationMissing("Active per-pole price for the service is missing."));
        }

        // Currency checks
        if (price.Currency != bundle.PricingCurrency || deposit.Currency != bundle.PricingCurrency)
        {
            return Result.Failure<ResolvedSurveyCommercialSnapshot>(
                SurveyApprovalError.PolicyConfigurationChanged("Mismatched currency between service price/deposit and policy bundle."));
        }

        // 9. Resolve dynamic pricing config (v3_survey_pricing_configs) and request quote snapshot (including Admin overrides)
        SurveyRequestQuoteSnapshot? requestQuote = null;
        if (surveyRequestId.HasValue && surveyRequestId.Value != Guid.Empty)
        {
            requestQuote = await context.SurveyRequestQuoteSnapshots
                .AsNoTracking()
                .SingleOrDefaultAsync(q => q.SurveyRequestId == surveyRequestId.Value, cancellationToken);
        }

        SurveyPricingConfig? pricingConfig = null;
        if (requestQuote?.PricingConfigId is Guid pinnedConfigId)
        {
            pricingConfig = await context.SurveyPricingConfigs
                .AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == pinnedConfigId, cancellationToken);
        }

        pricingConfig ??= await context.SurveyPricingConfigs
            .AsNoTracking()
            .OrderByDescending(c => c.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

        var pricingOptions = pricingConfig is not null
            ? SurveyPricingConfigResponse.ToEstimateOptions(pricingConfig)
            : fallbackPricingOptions?.Value ?? new SurveyPricingEstimateOptions();

        var isCombo = revision.ScreensDisease ||
            string.Equals(service.Code, "COMBO", StringComparison.OrdinalIgnoreCase);

        var effectivePricePerPole = requestQuote?.PricePerPole
            ?? (isCombo ? pricingOptions.PricePerPole * 2m : pricingOptions.PricePerPole);
        decimal? effectiveMappingRate = isCombo ? effectivePricePerPole / 2m : null;
        decimal? effectiveHealthRate = isCombo ? effectivePricePerPole - effectiveMappingRate!.Value : null;

        var effectiveMinTripFee = requestQuote?.MinimumTripFee
            ?? (isCombo ? pricingOptions.MinTripFeeCombo : pricingOptions.MinTripFeeMap);
        var effectiveTravelFee = requestQuote?.TravelFee ?? 0m;
        var effectiveDepositServicePart = requestQuote?.DepositServicePart
            ?? Math.Round(effectiveMinTripFee * pricingOptions.DepositRateOnFloor, 0, MidpointRounding.AwayFromZero);
        var effectiveDepositAmount = requestQuote?.DepositAmount
            ?? (effectiveDepositServicePart + effectiveTravelFee);
        var effectiveClaimWindowDays = pricingConfig?.RawImageRetentionDays ?? pricingOptions.RawImageRetentionDays;
        var effectiveCancellationCutoffHours = pricingConfig?.CancellationCutoffHours ?? pricingOptions.CancellationCutoffHours;

        return Result.Success(new ResolvedSurveyCommercialSnapshot(
            bundle.Id,
            bundle.PolicyFingerprint,
            revision.Id,
            revision.VersionNumber,
            service.Code,
            revision.MapsPoles,
            revision.ScreensDisease,
            price.Id,
            price.VersionNumber ?? 1,
            effectivePricePerPole,
            bundle.PricingCurrency,
            deposit.Id,
            requestQuote?.PricingConfigVersion ?? pricingConfig?.VersionNumber ?? deposit.VersionNumber,
            effectiveDepositAmount,
            claim.Id,
            claim.VersionNumber,
            effectiveClaimWindowDays,
            claim.TimeZoneId,
            claim.ExcludeNoticeDate,
            cancellation.Id,
            cancellation.VersionNumber,
            cancellation.RefundableBeforeCapture,
            cancellation.RetainDepositAfterCapture,
            cancellation.AllowedFreeNoShowReschedules,
            effectiveCancellationCutoffHours,
            evaluatedAt,
            effectiveMappingRate,
            effectiveHealthRate,
            PricingConfigId: requestQuote?.PricingConfigId ?? pricingConfig?.Id,
            PricingConfigVersion: requestQuote?.PricingConfigVersion ?? pricingConfig?.VersionNumber ?? 0,
            DistanceKm: requestQuote?.DistanceKm,
            DistanceSource: requestQuote?.DistanceSource,
            MinimumTripFee: effectiveMinTripFee,
            TravelFee: effectiveTravelFee,
            DepositServicePart: effectiveDepositServicePart,
            HealthClaimWindowDays: pricingConfig?.HealthClaimWindowDays ?? pricingOptions.HealthClaimWindowDays,
            MapClaimWindowDays: pricingConfig?.MapClaimWindowDays ?? pricingOptions.MapClaimWindowDays));
    }
}
