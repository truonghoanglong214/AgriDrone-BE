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
    TimeProvider timeProvider)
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

        var activePricing = await pricingConfigRepository.GetLatestAsync(cancellationToken);
        var pricingOptions = activePricing is not null
            ? SurveyPricingConfigResponse.ToEstimateOptions(activePricing)
            : fallbackPricingOptions.Value;

        var isCombo = string.Equals(
            surveyRequest.SurveyService?.Code,
            "COMBO",
            StringComparison.OrdinalIgnoreCase);
        var packageKind = isCombo
            ? SurveyPricingPackageKind.Combo
            : SurveyPricingPackageKind.Map;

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
            SurveyRequestQuoteResponse.FromSnapshot(quoteSnapshot));

        quoteSnapshot.ApplyAdminPricingOverride(
            pricingConfigId: activePricing?.Id,
            pricingConfigVersion: activePricing?.VersionNumber ?? 0,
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

        var updatedResponse = SurveyRequestQuoteResponse.FromSnapshot(quoteSnapshot);
        using var newData = JsonSerializer.SerializeToDocument(new
        {
            Quote = updatedResponse,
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

        return Result.Success(updatedResponse);
    }
}

