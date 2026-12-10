using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Abstractions.Persistence;
using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AgriDrone.Modules.Surveys.Application.Features.Pricing.PricingConfig;

// 1. Nhóm Giá dịch vụ & Cọc
public sealed record UpdateServicePricingConfigCommand(
    decimal PricePerPole,
    decimal MinTripFeeMap,
    decimal MinTripFeeCombo,
    decimal DepositRateOnFloor,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference) : IRequest<Result<ServicePricingSectionResponse>>;

// 2. Nhóm Trạm xuất phát & Phí di chuyển
public sealed record UpdateTravelPricingConfigCommand(
    double HubLatitude,
    double HubLongitude,
    decimal FreeRadiusKm,
    decimal TravelRatePerKm,
    decimal LongDistanceThresholdKm,
    decimal LongDistanceSurcharge,
    decimal MaxServiceRadiusKm,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference) : IRequest<Result<TravelPricingSectionResponse>>;

// 3. Nhóm Thời hạn vận hành (hủy / khiếu nại / bay lại)
public sealed record UpdateOperationalWindowsConfigCommand(
    int CancellationCutoffHours,
    int HealthClaimWindowDays,
    int MapClaimWindowDays,
    int ReflightScheduleWindowDays,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference) : IRequest<Result<OperationalWindowsSectionResponse>>;

// 4. Nhóm Chi phí nội bộ & Hoa hồng Manager
public sealed record UpdateOperatingCostsConfigCommand(
    decimal ManagerCommissionRate,
    decimal LocalCarFuelAllowance,
    decimal MonthlyFixedCost,
    decimal ReflightReservePerFlight,
    int? ExpectedLatestVersion,
    string ReasonCode,
    string? EvidenceReference) : IRequest<Result<OperatingCostsSectionResponse>>;

internal sealed class UpdateServicePricingConfigCommandValidator : AbstractValidator<UpdateServicePricingConfigCommand>
{
    public UpdateServicePricingConfigCommandValidator()
    {
        RuleFor(x => x.PricePerPole).GreaterThan(0m).Must(IsWholeVnd).WithMessage("PricePerPole must be a positive whole VND amount.");
        RuleFor(x => x.MinTripFeeMap).GreaterThan(0m).Must(IsWholeVnd).WithMessage("MinTripFeeMap must be a positive whole VND amount.");
        RuleFor(x => x.MinTripFeeCombo).GreaterThan(0m).Must(IsWholeVnd).WithMessage("MinTripFeeCombo must be a positive whole VND amount.");
        RuleFor(x => x.DepositRateOnFloor).GreaterThan(0m).LessThanOrEqualTo(1m);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500).When(x => x.EvidenceReference is not null);
    }

    private static bool IsWholeVnd(decimal amount) => amount == decimal.Truncate(amount);
}

internal sealed class UpdateTravelPricingConfigCommandValidator : AbstractValidator<UpdateTravelPricingConfigCommand>
{
    public UpdateTravelPricingConfigCommandValidator()
    {
        RuleFor(x => x.HubLatitude).InclusiveBetween(-90.0, 90.0);
        RuleFor(x => x.HubLongitude).InclusiveBetween(-180.0, 180.0);
        RuleFor(x => x.FreeRadiusKm).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.LongDistanceThresholdKm).GreaterThanOrEqualTo(x => x.FreeRadiusKm);
        RuleFor(x => x.MaxServiceRadiusKm).GreaterThanOrEqualTo(x => x.LongDistanceThresholdKm);
        RuleFor(x => x.TravelRatePerKm).GreaterThanOrEqualTo(0m).Must(IsWholeVnd).WithMessage("TravelRatePerKm must be a non-negative whole VND amount.");
        RuleFor(x => x.LongDistanceSurcharge).GreaterThanOrEqualTo(0m).Must(IsWholeVnd).WithMessage("LongDistanceSurcharge must be a non-negative whole VND amount.");
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500).When(x => x.EvidenceReference is not null);
    }

    private static bool IsWholeVnd(decimal amount) => amount == decimal.Truncate(amount);
}

internal sealed class UpdateOperationalWindowsConfigCommandValidator : AbstractValidator<UpdateOperationalWindowsConfigCommand>
{
    public UpdateOperationalWindowsConfigCommandValidator()
    {
        RuleFor(x => x.CancellationCutoffHours).InclusiveBetween(0, 168);
        RuleFor(x => x.HealthClaimWindowDays).InclusiveBetween(1, 365);
        RuleFor(x => x.MapClaimWindowDays).InclusiveBetween(1, 365);
        RuleFor(x => x.ReflightScheduleWindowDays).InclusiveBetween(1, 90);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500).When(x => x.EvidenceReference is not null);
    }
}

internal sealed class UpdateOperatingCostsConfigCommandValidator : AbstractValidator<UpdateOperatingCostsConfigCommand>
{
    public UpdateOperatingCostsConfigCommandValidator()
    {
        RuleFor(x => x.ManagerCommissionRate).InclusiveBetween(0m, 1m);
        RuleFor(x => x.LocalCarFuelAllowance).GreaterThanOrEqualTo(0m).Must(IsWholeVnd);
        RuleFor(x => x.MonthlyFixedCost).GreaterThanOrEqualTo(0m).Must(IsWholeVnd);
        RuleFor(x => x.ReflightReservePerFlight).GreaterThanOrEqualTo(0m).Must(IsWholeVnd);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500).When(x => x.EvidenceReference is not null);
    }

    private static bool IsWholeVnd(decimal amount) => amount == decimal.Truncate(amount);
}

internal sealed class UpdateSurveyPricingConfigSectionCommandHandler(
    ISurveyPricingConfigRepository repository,
    ISurveysUnitOfWork unitOfWork,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    IOptions<SurveyPricingEstimateOptions> fallbackOptions,
    TimeProvider timeProvider)
    : IRequestHandler<UpdateServicePricingConfigCommand, Result<ServicePricingSectionResponse>>,
      IRequestHandler<UpdateTravelPricingConfigCommand, Result<TravelPricingSectionResponse>>,
      IRequestHandler<UpdateOperationalWindowsConfigCommand, Result<OperationalWindowsSectionResponse>>,
      IRequestHandler<UpdateOperatingCostsConfigCommand, Result<OperatingCostsSectionResponse>>
{
    public async Task<Result<ServicePricingSectionResponse>> Handle(
        UpdateServicePricingConfigCommand request,
        CancellationToken cancellationToken)
    {
        var saved = await SaveNewVersionAsync(
            auditAction: "UPDATE_SURVEY_SERVICE_PRICING_CONFIG",
            expectedLatestVersion: request.ExpectedLatestVersion,
            reasonCode: request.ReasonCode,
            evidenceReference: request.EvidenceReference,
            applyChanges: state =>
            {
                state.PricePerPole = request.PricePerPole;
                state.MinTripFeeMap = request.MinTripFeeMap;
                state.MinTripFeeCombo = request.MinTripFeeCombo;
                state.DepositRateOnFloor = request.DepositRateOnFloor;
            },
            cancellationToken);

        return saved.IsSuccess
            ? Result.Success(ServicePricingSectionResponse.FromFull(saved.Value))
            : Result.Failure<ServicePricingSectionResponse>(saved.Error);
    }

    public async Task<Result<TravelPricingSectionResponse>> Handle(
        UpdateTravelPricingConfigCommand request,
        CancellationToken cancellationToken)
    {
        var saved = await SaveNewVersionAsync(
            auditAction: "UPDATE_SURVEY_TRAVEL_CONFIG",
            expectedLatestVersion: request.ExpectedLatestVersion,
            reasonCode: request.ReasonCode,
            evidenceReference: request.EvidenceReference,
            applyChanges: state =>
            {
                state.HubLatitude = request.HubLatitude;
                state.HubLongitude = request.HubLongitude;
                state.FreeRadiusKm = request.FreeRadiusKm;
                state.TravelRatePerKm = request.TravelRatePerKm;
                state.LongDistanceThresholdKm = request.LongDistanceThresholdKm;
                state.LongDistanceSurcharge = request.LongDistanceSurcharge;
                state.MaxServiceRadiusKm = request.MaxServiceRadiusKm;
            },
            cancellationToken);

        return saved.IsSuccess
            ? Result.Success(TravelPricingSectionResponse.FromFull(saved.Value))
            : Result.Failure<TravelPricingSectionResponse>(saved.Error);
    }

    public async Task<Result<OperationalWindowsSectionResponse>> Handle(
        UpdateOperationalWindowsConfigCommand request,
        CancellationToken cancellationToken)
    {
        var saved = await SaveNewVersionAsync(
            auditAction: "UPDATE_SURVEY_OPERATIONAL_WINDOWS_CONFIG",
            expectedLatestVersion: request.ExpectedLatestVersion,
            reasonCode: request.ReasonCode,
            evidenceReference: request.EvidenceReference,
            applyChanges: state =>
            {
                state.CancellationCutoffHours = request.CancellationCutoffHours;
                state.HealthClaimWindowDays = request.HealthClaimWindowDays;
                state.MapClaimWindowDays = request.MapClaimWindowDays;
                state.ReflightScheduleWindowDays = request.ReflightScheduleWindowDays;
            },
            cancellationToken);

        return saved.IsSuccess
            ? Result.Success(OperationalWindowsSectionResponse.FromFull(saved.Value))
            : Result.Failure<OperationalWindowsSectionResponse>(saved.Error);
    }

    public async Task<Result<OperatingCostsSectionResponse>> Handle(
        UpdateOperatingCostsConfigCommand request,
        CancellationToken cancellationToken)
    {
        var saved = await SaveNewVersionAsync(
            auditAction: "UPDATE_SURVEY_OPERATING_COSTS_CONFIG",
            expectedLatestVersion: request.ExpectedLatestVersion,
            reasonCode: request.ReasonCode,
            evidenceReference: request.EvidenceReference,
            applyChanges: state =>
            {
                state.ManagerCommissionRate = request.ManagerCommissionRate;
                state.LocalCarFuelAllowance = request.LocalCarFuelAllowance;
                state.MonthlyFixedCost = request.MonthlyFixedCost;
                state.ReflightReservePerFlight = request.ReflightReservePerFlight;
            },
            cancellationToken);

        return saved.IsSuccess
            ? Result.Success(OperatingCostsSectionResponse.FromFull(saved.Value))
            : Result.Failure<OperatingCostsSectionResponse>(saved.Error);
    }

    private async Task<Result<SurveyPricingConfigResponse>> SaveNewVersionAsync(
        string auditAction,
        int? expectedLatestVersion,
        string reasonCode,
        string? evidenceReference,
        Action<SurveyPricingEstimateOptions> applyChanges,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid actorId)
        {
            return Result.Failure<SurveyPricingConfigResponse>(BusinessPolicyError.CurrentUserRequired());
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                async ct =>
                {
                    await unitOfWork.AcquireBusinessPolicyWriteLockAsync(ct);
                    return await SaveLockedAsync(
                        auditAction,
                        expectedLatestVersion,
                        reasonCode,
                        evidenceReference,
                        applyChanges,
                        actorId,
                        ct);
                },
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<SurveyPricingConfigResponse>(BusinessPolicyError.ConcurrentUpdate());
        }
        catch (DbUpdateException ex)
        {
            return Result.Failure<SurveyPricingConfigResponse>(BusinessPolicyError.ConcurrentUpdate(ex.Message));
        }
    }

    private async Task<Result<SurveyPricingConfigResponse>> SaveLockedAsync(
        string auditAction,
        int? expectedLatestVersion,
        string reasonCode,
        string? evidenceReference,
        Action<SurveyPricingEstimateOptions> applyChanges,
        Guid actorId,
        CancellationToken cancellationToken)
    {
        var latest = await repository.GetLatestAsync(cancellationToken);
        var currentLatestVersion = latest?.VersionNumber ?? 0;

        if (expectedLatestVersion.HasValue && expectedLatestVersion.Value != currentLatestVersion)
        {
            return Result.Failure<SurveyPricingConfigResponse>(
                BusinessPolicyError.PredecessorMismatch(expectedLatestVersion.Value, currentLatestVersion));
        }

        var nextState = latest is not null
            ? SurveyPricingConfigResponse.ToEstimateOptions(latest)
            : CloneOptions(fallbackOptions.Value);
        applyChanges(nextState);

        var now = timeProvider.GetUtcNow();
        if (latest is not null && !latest.EffectiveTo.HasValue)
        {
            var closeAt = now > latest.EffectiveFrom ? now : latest.EffectiveFrom.AddTicks(1);
            latest.CloseAt(closeAt);
            now = closeAt;
        }

        SurveyPricingConfig next;
        try
        {
            next = SurveyPricingConfig.Create(
                id: Guid.CreateVersion7(),
                versionNumber: currentLatestVersion + 1,
                predecessorVersionId: latest?.Id,
                hubLatitude: nextState.HubLatitude,
                hubLongitude: nextState.HubLongitude,
                pricePerPole: nextState.PricePerPole,
                minTripFeeMap: nextState.MinTripFeeMap,
                minTripFeeCombo: nextState.MinTripFeeCombo,
                freeRadiusKm: nextState.FreeRadiusKm,
                travelRatePerKm: nextState.TravelRatePerKm,
                longDistanceThresholdKm: nextState.LongDistanceThresholdKm,
                longDistanceSurcharge: nextState.LongDistanceSurcharge,
                maxServiceRadiusKm: nextState.MaxServiceRadiusKm,
                depositRateOnFloor: nextState.DepositRateOnFloor,
                cancellationCutoffHours: nextState.CancellationCutoffHours,
                healthClaimWindowDays: nextState.HealthClaimWindowDays,
                mapClaimWindowDays: nextState.MapClaimWindowDays,
                reflightScheduleWindowDays: nextState.ReflightScheduleWindowDays,
                managerCommissionRate: nextState.ManagerCommissionRate,
                localCarFuelAllowance: nextState.LocalCarFuelAllowance,
                monthlyFixedCost: nextState.MonthlyFixedCost,
                reflightReservePerFlight: nextState.ReflightReservePerFlight,
                effectiveFrom: now,
                createdBy: actorId,
                createdAt: now,
                reasonCode: reasonCode,
                evidenceReference: evidenceReference);
        }
        catch (Exception ex) when (ex is ArgumentException or SurveyDomainException)
        {
            return Result.Failure<SurveyPricingConfigResponse>(
                AppError.Validation("SurveyPricingConfig.Invalid", ex.Message));
        }

        var response = SurveyPricingConfigResponse.FromEntity(next);
        using var newData = JsonSerializer.SerializeToDocument(response);
        using var oldData = latest is not null
            ? JsonSerializer.SerializeToDocument(SurveyPricingConfigResponse.FromEntity(latest))
            : JsonSerializer.SerializeToDocument(new { PredecessorVersion = 0 });

        repository.Add(next);

        auditWriter.AddSystemAdminAction(
            unitOfWork,
            actorId,
            executionContext.CorrelationId,
            "SurveyPricingConfig",
            next.Id,
            auditAction,
            oldData,
            newData,
            now);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(response);
    }

    private static SurveyPricingEstimateOptions CloneOptions(SurveyPricingEstimateOptions source) =>
        new()
        {
            HubLatitude = source.HubLatitude,
            HubLongitude = source.HubLongitude,
            PricePerPole = source.PricePerPole,
            MinTripFeeMap = source.MinTripFeeMap,
            MinTripFeeCombo = source.MinTripFeeCombo,
            FreeRadiusKm = source.FreeRadiusKm,
            TravelRatePerKm = source.TravelRatePerKm,
            LongDistanceThresholdKm = source.LongDistanceThresholdKm,
            LongDistanceSurcharge = source.LongDistanceSurcharge,
            MaxServiceRadiusKm = source.MaxServiceRadiusKm,
            DepositRateOnFloor = source.DepositRateOnFloor,
            CancellationCutoffHours = source.CancellationCutoffHours,
            HealthClaimWindowDays = source.HealthClaimWindowDays,
            MapClaimWindowDays = source.MapClaimWindowDays,
            ReflightScheduleWindowDays = source.ReflightScheduleWindowDays,
            ManagerCommissionRate = source.ManagerCommissionRate,
            LocalCarFuelAllowance = source.LocalCarFuelAllowance,
            MonthlyFixedCost = source.MonthlyFixedCost,
            ReflightReservePerFlight = source.ReflightReservePerFlight
        };
}
