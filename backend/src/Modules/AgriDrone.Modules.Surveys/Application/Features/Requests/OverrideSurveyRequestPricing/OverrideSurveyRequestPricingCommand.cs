using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;
using AgriDrone.Modules.Surveys.Application.Features.Requests.Common;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Application.Features.Requests.OverrideSurveyRequestPricing;

public sealed record OverrideSurveyRequestPricingCommand(
    Guid SurveyRequestId,
    decimal OverrideDistanceKm,
    decimal? OverrideLongDistanceSurcharge,
    uint ExpectedVersion,
    string Reason,
    string? EvidenceReference) : IRequest<Result<SurveyRequestQuoteResponse>>;

internal sealed class OverrideSurveyRequestPricingCommandValidator
    : AbstractValidator<OverrideSurveyRequestPricingCommand>
{
    public OverrideSurveyRequestPricingCommandValidator()
    {
        RuleFor(x => x.SurveyRequestId).NotEmpty();
        RuleFor(x => x.OverrideDistanceKm).InclusiveBetween(0m, 5_000m);
        RuleFor(x => x.OverrideLongDistanceSurcharge)
            .InclusiveBetween(0m, 50_000_000m)
            .Must(v => !v.HasValue || v.Value == decimal.Truncate(v.Value))
            .WithMessage("OverrideLongDistanceSurcharge must be a non-negative whole VND amount.")
            .When(x => x.OverrideLongDistanceSurcharge.HasValue);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.EvidenceReference).MaximumLength(500).When(x => x.EvidenceReference is not null);
    }
}

internal sealed class OverrideSurveyRequestPricingCommandHandler(
    ISurveyRequestRepository requestRepository,
    ISurveyPricingConfigRepository pricingConfigRepository,
    ISurveysUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    IOptions<SurveyPricingEstimateOptions> fallbackPricingOptions,
    TimeProvider timeProvider,
    IBusinessPolicyRepository? businessPolicyRepository = null)
    : IRequestHandler<OverrideSurveyRequestPricingCommand, Result<SurveyRequestQuoteResponse>>
{
    public async Task<Result<SurveyRequestQuoteResponse>> Handle(
        OverrideSurveyRequestPricingCommand request,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized ||
            executionContext.ActorId is not Guid actorId ||
            executionContext.CorrelationId == Guid.Empty)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(
                SurveyRequestError.CurrentSystemAdminRequired());
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                ct => OverrideLockedAsync(request, actorId, ct),
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(SurveyRequestError.VersionConflict());
        }
    }

    private async Task<Result<SurveyRequestQuoteResponse>> OverrideLockedAsync(
        OverrideSurveyRequestPricingCommand request,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var surveyRequest = await requestRepository.GetByIdAsync(request.SurveyRequestId, cancellationToken);
        if (surveyRequest is null)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(
                SurveyRequestError.NotFound(request.SurveyRequestId));
        }

        if (surveyRequest.Status is not (SurveyRequestStatus.Submitted or SurveyRequestStatus.UnderReview))
        {
            return Result.Failure<SurveyRequestQuoteResponse>(
                SurveyRequestError.PricingOverrideNotAllowed(surveyRequest.Id));
        }

        try
        {
            surveyRequest.EnsureVersion(request.ExpectedVersion);
        }
        catch (SurveyDomainException)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(SurveyRequestError.VersionConflict());
        }

        var quoteSnapshot = await requestRepository.GetQuoteSnapshotForUpdateByRequestIdAsync(
            surveyRequest.Id,
            cancellationToken);
        if (quoteSnapshot is null)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(
                SurveyRequestError.InvalidInput("Survey request does not have a quote snapshot to override."));
        }

        var revision = businessPolicyRepository is not null
            ? await businessPolicyRepository.GetRevisionByIdAsync(
                quoteSnapshot.SurveyServiceRevisionId,
                cancellationToken)
            : null;

        var isCombo = SurveyPricingEstimator.IsComboPackage(
            revision?.ScreensDisease,
            surveyRequest.SurveyService?.Code);
        var packageKind = SurveyPricingEstimator.ResolvePackageKind(
            revision?.ScreensDisease,
            surveyRequest.SurveyService?.Code);

        // Giữ nguyên bảng giá đã chốt tại thời điểm khách gửi yêu cầu (không lấy bảng giá mới nhất của các đơn sau).
        var pinnedPricing = quoteSnapshot.PricingConfigId is Guid pinnedConfigId
            ? await pricingConfigRepository.GetByIdAsync(pinnedConfigId, cancellationToken)
            : null;
        var pricingOptions = BuildPinnedPricingOptions(pinnedPricing, quoteSnapshot, isCombo, fallbackPricingOptions.Value);

        var estimate = SurveyPricingEstimator.Calculate(
            packageKind,
            request.OverrideDistanceKm,
            "MANUAL_OVERRIDE",
            estimatedDriveDurationMinutes: null,
            quoteSnapshot.EstimatedPoleCount,
            request.OverrideLongDistanceSurcharge,
            pricingOptions);

        if (!estimate.IsServiceable)
        {
            return Result.Failure<SurveyRequestQuoteResponse>(
                SurveyRequestError.OutOfServiceRange(
                    estimate.DistanceKm,
                    pricingOptions.MaxServiceRadiusKm,
                    estimate.DistanceSource));
        }

        var effectivePricePerPole = isCombo
            ? pricingOptions.PricePerPole * 2m
            : pricingOptions.PricePerPole;

        var now = timeProvider.GetUtcNow();
        using var oldData = JsonSerializer.SerializeToDocument(
            SurveyRequestQuoteResponse.FromSnapshot(quoteSnapshot, surveyRequest.Version));

        quoteSnapshot.ApplyAdminPricingOverride(
            pricingConfigId: pinnedPricing?.Id ?? quoteSnapshot.PricingConfigId,
            pricingConfigVersion: pinnedPricing?.VersionNumber ?? quoteSnapshot.PricingConfigVersion ?? 0,
            pricePerPole: effectivePricePerPole,
            distanceKm: estimate.DistanceKm,
            minimumTripFee: estimate.MinimumTripFee,
            travelFee: estimate.TravelFee!.Value,
            depositServicePart: estimate.DepositServicePart!.Value,
            depositAmount: estimate.DepositAmount!.Value,
            estimatedServiceFee: estimate.EstimatedServiceFee!.Value,
            indicativeTotalAmount: estimate.EstimatedTotalInvoice!.Value,
            reason: request.Reason,
            overriddenBy: actorId,
            overriddenAt: now);

        surveyRequest.RecordPricingOverride(now);

        using var newData = JsonSerializer.SerializeToDocument(new
        {
            Quote = SurveyRequestQuoteResponse.FromSnapshot(quoteSnapshot, surveyRequest.Version),
            request.EvidenceReference
        });

        auditWriter.AddSystemAdminAction(
            unitOfWork,
            actorId,
            executionContext.CorrelationId,
            "SurveyRequestQuoteSnapshot",
            quoteSnapshot.Id,
            "ADMIN_OVERRIDE_SURVEY_REQUEST_PRICING",
            oldData,
            newData,
            now);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Đọc lại surveyRequest.Version SAU SaveChangesAsync để nhận đúng xmin PostgreSQL cập nhật mới nhất.
        return Result.Success(SurveyRequestQuoteResponse.FromSnapshot(quoteSnapshot, surveyRequest.Version));
    }

    private static SurveyPricingEstimateOptions BuildPinnedPricingOptions(
        SurveyPricingConfig? pinnedPricing,
        SurveyRequestQuoteSnapshot quoteSnapshot,
        bool isCombo,
        SurveyPricingEstimateOptions fallback)
    {
        if (pinnedPricing is not null)
        {
            return SurveyPricingConfigResponse.ToEstimateOptions(pinnedPricing);
        }

        var pinnedUnitPricePerService = quoteSnapshot.PricePerPole > 0m
            ? (isCombo ? Math.Round(quoteSnapshot.PricePerPole / 2m, 0, MidpointRounding.AwayFromZero) : quoteSnapshot.PricePerPole)
            : fallback.PricePerPole;

        return new SurveyPricingEstimateOptions
        {
            HubLatitude = fallback.HubLatitude,
            HubLongitude = fallback.HubLongitude,
            PricePerPole = pinnedUnitPricePerService,
            MinTripFeeMap = !isCombo && quoteSnapshot.MinimumTripFee is > 0m
                ? quoteSnapshot.MinimumTripFee.Value
                : fallback.MinTripFeeMap,
            MinTripFeeCombo = isCombo && quoteSnapshot.MinimumTripFee is > 0m
                ? quoteSnapshot.MinimumTripFee.Value
                : fallback.MinTripFeeCombo,
            FreeRadiusKm = fallback.FreeRadiusKm,
            TravelRatePerKm = fallback.TravelRatePerKm,
            LongDistanceThresholdKm = fallback.LongDistanceThresholdKm,
            LongDistanceSurcharge = fallback.LongDistanceSurcharge,
            MaxServiceRadiusKm = fallback.MaxServiceRadiusKm,
            DepositRateOnFloor = fallback.DepositRateOnFloor,
            ManagerCommissionRate = fallback.ManagerCommissionRate,
            LocalCarFuelAllowance = fallback.LocalCarFuelAllowance,
            CancellationCutoffHours = fallback.CancellationCutoffHours,
            HealthClaimWindowDays = fallback.HealthClaimWindowDays,
            MapClaimWindowDays = fallback.MapClaimWindowDays,
            ReflightScheduleWindowDays = fallback.ReflightScheduleWindowDays,
            MonthlyFixedCost = fallback.MonthlyFixedCost,
            ReflightReservePerFlight = fallback.ReflightReservePerFlight
        };
    }
}

