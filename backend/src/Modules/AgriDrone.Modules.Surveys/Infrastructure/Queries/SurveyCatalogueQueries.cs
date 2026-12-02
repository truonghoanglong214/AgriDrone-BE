using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.Modules.Surveys.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Surveys.Infrastructure.Queries;

internal sealed class SurveyCatalogueQueries(SurveysDbContext context)
    : ISurveyCatalogueQueries
{
    public async Task<IReadOnlyList<PublicSurveyServiceCatalogueItem>>
        GetPublicCatalogueAsync(
            DateTimeOffset evaluatedAt,
            CancellationToken cancellationToken = default)
    {
        EnsureUtc(evaluatedAt, nameof(evaluatedAt));

        var services = await context.SurveyServices
            .AsNoTracking()
            .Where(service =>
                service.Scope == ContractScope.Legacy &&
                service.ServiceType == SurveyServiceType.PlantHealth &&
                (service.Status == SurveyServiceStatus.Active ||
                 service.Status == SurveyServiceStatus.Experimental))
            .OrderBy(service => service.Code)
            .Select(service => new ServiceRow(
                service.Id,
                service.Code,
                service.Name,
                service.Description,
                service.ServiceType!.Value,
                service.Status,
                service.Version,
                service.CreatedAt,
                service.UpdatedAt))
            .ToListAsync(cancellationToken);

        if (services.Count == 0)
        {
            return [];
        }

        var serviceIds = services.Select(service => service.Id).ToArray();
        var effectivePrices = await context.SurveyServicePrices
            .AsNoTracking()
            .Where(price =>
                serviceIds.Contains(price.SurveyServiceId) &&
                price.PricePerPole != null &&
                price.Currency == "VND" &&
                price.EffectiveFrom <= evaluatedAt &&
                (!price.EffectiveTo.HasValue ||
                 evaluatedAt < price.EffectiveTo.Value))
            .OrderBy(price => price.SurveyServiceId)
            .ThenByDescending(price => price.EffectiveFrom)
            .ThenByDescending(price => price.Id)
            .Select(price => new PriceRow(
                price.Id,
                price.SurveyServiceId,
                price.PricePerPole,
                price.PricePerHa,
                price.Currency,
                price.EffectiveFrom,
                price.EffectiveTo,
                price.CreatedBy,
                price.CreatedAt,
                price.MappingPricePerPole,
                price.PlantHealthPricePerPole))
            .ToListAsync(cancellationToken);

        EnsureAtMostOneEffectivePrice(effectivePrices, evaluatedAt);
        var pricesByService = effectivePrices.ToDictionary(
            price => price.SurveyServiceId);

        return services
            .Where(service => pricesByService.ContainsKey(service.Id))
            .Select(service =>
            {
                var price = pricesByService[service.Id];
                return new PublicSurveyServiceCatalogueItem(
                    service.Id,
                    service.Code,
                    service.Name,
                    service.Description,
                    service.ServiceType,
                    service.Status,
                    price.Id,
                    price.PricePerPole!.Value.Amount,
                    price.Currency,
                    price.EffectiveFrom,
                    price.EffectiveTo);
            })
            .ToArray();
    }

    public async Task<PublicCatalogueV3Result?> GetPublicCatalogueV3Async(
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default)
    {
        EnsureUtc(evaluatedAt, nameof(evaluatedAt));

        var activation = await context.BusinessPolicyActivations
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.Id == BusinessPolicyActivation.SingletonId,
                cancellationToken);

        if (activation is null)
        {
            return null;
        }

        var bundle = await context.BusinessPolicyVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                v => v.Id == activation.ActiveBusinessPolicyVersionId,
                cancellationToken);

        if (bundle is null || !bundle.IsEffectiveAt(evaluatedAt))
        {
            return null;
        }

        var deposit = await context.SurveyDepositPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                d => d.Id == bundle.SurveyDepositPolicyId,
                cancellationToken);

        if (deposit is null || !deposit.IsEffectiveAt(evaluatedAt))
        {
            return null;
        }

        var claim = await context.ClaimPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.Id == bundle.ClaimPolicyId,
                cancellationToken);

        if (claim is null || !claim.IsEffectiveAt(evaluatedAt))
        {
            return null;
        }

        var cancellation = await context.CancellationPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.Id == bundle.CancellationPolicyId,
                cancellationToken);

        if (cancellation is null || !cancellation.IsEffectiveAt(evaluatedAt))
        {
            return null;
        }

        var bundleRevisionIds = bundle.ServiceRevisionIds;
        var revisions = await context.SurveyServiceRevisions
            .AsNoTracking()
            .Where(r => bundleRevisionIds.Contains(r.Id) &&
                        r.EffectiveFrom <= evaluatedAt &&
                        (!r.EffectiveTo.HasValue || evaluatedAt < r.EffectiveTo.Value))
            .ToListAsync(cancellationToken);

        if (revisions.Count == 0)
        {
            return null;
        }

        var serviceIds = revisions.Select(r => r.SurveyServiceId).Distinct().ToArray();
        var services = await context.SurveyServices
            .AsNoTracking()
            .Where(s => serviceIds.Contains(s.Id) &&
                        s.Scope == ContractScope.V3 &&
                        s.Status == SurveyServiceStatus.Active)
            .OrderBy(s => s.Code)
            .ToListAsync(cancellationToken);

        var activePrices = await context.SurveyServicePrices
            .AsNoTracking()
            .Where(p => serviceIds.Contains(p.SurveyServiceId) &&
                        p.VersionNumber.HasValue &&
                        p.PricePerPole != null &&
                        p.Currency == "VND" &&
                        p.EffectiveFrom <= evaluatedAt &&
                        (!p.EffectiveTo.HasValue || evaluatedAt < p.EffectiveTo.Value))
            .ToListAsync(cancellationToken);

        var pricesByService = activePrices
            .GroupBy(p => p.SurveyServiceId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.EffectiveFrom).First());

        var revisionsByService = revisions
            .GroupBy(r => r.SurveyServiceId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.EffectiveFrom).First());

        var serviceItems = new List<PublicCatalogueV3ServiceItem>();
        foreach (var service in services)
        {
            if (!pricesByService.TryGetValue(service.Id, out var price) ||
                !revisionsByService.TryGetValue(service.Id, out var rev))
            {
                continue;
            }

            var preliminaryLimitations = GetPreliminaryLimitations(service.Code);

            serviceItems.Add(new PublicCatalogueV3ServiceItem(
                SurveyServiceId: service.Id,
                Code: service.Code,
                RevisionId: rev.Id,
                RevisionVersionNumber: rev.VersionNumber,
                Name: rev.Name,
                Description: rev.Description,
                MapsPoles: rev.MapsPoles,
                ScreensDisease: rev.ScreensDisease,
                PriceVersionId: price.Id,
                PriceVersionNumber: price.VersionNumber!.Value,
                PricePerPole: price.PricePerPole!.Value.Amount,
                Currency: price.Currency,
                PreliminaryLimitations: preliminaryLimitations,
                MappingPricePerPole: string.Equals(service.Code, "COMBO", StringComparison.OrdinalIgnoreCase)
                    ? price.MappingPricePerPole
                    : null,
                PlantHealthPricePerPole: string.Equals(service.Code, "COMBO", StringComparison.OrdinalIgnoreCase)
                    ? price.PlantHealthPricePerPole
                    : null));
        }

        var isBookable = activation.PublicIntakeEnabled && activation.CaptureEnabled && activation.ReleaseEnabled;

        var policySummary = new PublicCatalogueV3PolicySummary(
            BundleVersionId: bundle.Id,
            BundleVersionNumber: bundle.VersionNumber,
            PolicyFingerprint: bundle.PolicyFingerprint,
            PricingCurrency: bundle.PricingCurrency,
            ClaimWindowDays: claim.CalendarWindowDays,
            ClaimTimeZoneId: claim.TimeZoneId,
            ExcludeNoticeDate: claim.ExcludeNoticeDate,
            RefundableBeforeCapture: cancellation.RefundableBeforeCapture,
            RetainDepositAfterCapture: cancellation.RetainDepositAfterCapture,
            AllowedFreeNoShowReschedules: cancellation.AllowedFreeNoShowReschedules,
            OwnerCancellationCutoffHours: cancellation.OwnerCancellationCutoffHours);

        var sharedDeposit = new PublicCatalogueV3SharedDeposit(
            DepositPolicyId: deposit.Id,
            VersionNumber: deposit.VersionNumber,
            Amount: deposit.Amount,
            Currency: deposit.Currency);

        return new PublicCatalogueV3Result(
            EvaluatedAt: evaluatedAt,
            IsBookable: isBookable,
            PolicySummary: policySummary,
            SharedDeposit: sharedDeposit,
            Services: serviceItems);
    }

    private static IReadOnlyList<string> GetPreliminaryLimitations(string code) =>
        code.Trim().ToUpperInvariant() switch
        {
            "MAP" =>
            [
                "Boundary and pole mapping baseline only.",
                "Disease screening is not assessed in this service tier."
            ],
            "COMBO" =>
            [
                "Screening suspected findings for configured conditions only (2-3 labels).",
                "Findings require expert agronomist review before confirmation."
            ],
            _ => []
        };

    public async Task<IReadOnlyList<SurveyServiceCatalogueItem>>
        GetCatalogueAsync(
            DateTimeOffset evaluatedAt,
            CancellationToken cancellationToken = default)
    {
        EnsureUtc(evaluatedAt, nameof(evaluatedAt));

        var services = await context.SurveyServices
            .AsNoTracking()
            .Where(service =>
                service.Scope == ContractScope.Legacy &&
                service.ServiceType != null)
            .OrderBy(service => service.Code)
            .Select(service => new ServiceRow(
                service.Id,
                service.Code,
                service.Name,
                service.Description,
                service.ServiceType!.Value,
                service.Status,
                service.Version,
                service.CreatedAt,
                service.UpdatedAt))
            .ToListAsync(cancellationToken);

        if (services.Count == 0)
        {
            return [];
        }

        var serviceIds = services.Select(service => service.Id).ToArray();
        var effectivePrices = await context.SurveyServicePrices
            .AsNoTracking()
            .Where(price =>
                serviceIds.Contains(price.SurveyServiceId) &&
                price.PricePerPole != null &&
                price.Currency == "VND" &&
                price.EffectiveFrom <= evaluatedAt &&
                (!price.EffectiveTo.HasValue ||
                 evaluatedAt < price.EffectiveTo.Value))
            .OrderBy(price => price.SurveyServiceId)
            .ThenByDescending(price => price.EffectiveFrom)
            .ThenByDescending(price => price.Id)
            .Select(price => new PriceRow(
                price.Id,
                price.SurveyServiceId,
                price.PricePerPole,
                price.PricePerHa,
                price.Currency,
                price.EffectiveFrom,
                price.EffectiveTo,
                price.CreatedBy,
                price.CreatedAt,
                price.MappingPricePerPole,
                price.PlantHealthPricePerPole))
            .ToListAsync(cancellationToken);

        EnsureAtMostOneEffectivePrice(effectivePrices, evaluatedAt);
        var currentPricesByService = effectivePrices.ToDictionary(
            price => price.SurveyServiceId,
            price => new EffectiveSurveyServicePrice(
                price.Id,
                price.SurveyServiceId,
                price.PricePerPole!.Value.Amount,
                price.Currency,
                price.EffectiveFrom,
                price.EffectiveTo, price.MappingPricePerPole, price.PlantHealthPricePerPole));

        return services.Select(service => new SurveyServiceCatalogueItem(
                service.Id,
                service.Code,
                service.Name,
                service.Description,
                service.ServiceType,
                service.Status,
                service.Version,
                service.CreatedAt,
                service.UpdatedAt,
                currentPricesByService.GetValueOrDefault(service.Id)))
            .ToArray();
    }

    public async Task<IReadOnlyList<SurveyServicePriceHistoryItem>>
        GetPriceHistoryAsync(
            Guid surveyServiceId,
            CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(
            surveyServiceId,
            Guid.Empty);

        var prices = await LoadPricesAsync(
            surveyServiceId,
            cancellationToken);
        return prices.Select(ToHistoryItem).ToArray();
    }

    public async Task<EffectiveSurveyServicePrice?>
        GetEffectivePerPolePriceAsync(
            Guid surveyServiceId,
            DateTimeOffset evaluatedAt,
            CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(
            surveyServiceId,
            Guid.Empty);
        EnsureUtc(evaluatedAt, nameof(evaluatedAt));

        var prices = await context.SurveyServicePrices
            .AsNoTracking()
            .Where(price =>
                price.SurveyServiceId == surveyServiceId &&
                price.PricePerPole != null &&
                price.EffectiveFrom <= evaluatedAt &&
                (!price.EffectiveTo.HasValue ||
                 evaluatedAt < price.EffectiveTo.Value))
            .OrderByDescending(price => price.EffectiveFrom)
            .ThenByDescending(price => price.Id)
            .Take(2)
            .Select(price => new PriceRow(
                price.Id,
                price.SurveyServiceId,
                price.PricePerPole,
                price.PricePerHa,
                price.Currency,
                price.EffectiveFrom,
                price.EffectiveTo,
                price.CreatedBy,
                price.CreatedAt,
                price.MappingPricePerPole,
                price.PlantHealthPricePerPole))
            .ToListAsync(cancellationToken);

        EnsureAtMostOneEffectivePrice(prices, evaluatedAt);
        if (prices.Count == 0)
        {
            return null;
        }

        var price = prices[0];
        return new EffectiveSurveyServicePrice(
            price.Id,
            price.SurveyServiceId,
            price.PricePerPole!.Value.Amount,
            price.Currency,
            price.EffectiveFrom,
            price.EffectiveTo, price.MappingPricePerPole, price.PlantHealthPricePerPole);
    }

    public Task<bool> HasOverlappingPerPolePriceAsync(
        Guid surveyServiceId,
        DateTimeOffset effectiveFrom,
        DateTimeOffset? effectiveTo,
        Guid? excludingPriceId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(
            surveyServiceId,
            Guid.Empty);
        EnsureUtc(effectiveFrom, nameof(effectiveFrom));
        if (effectiveTo.HasValue)
        {
            EnsureUtc(effectiveTo.Value, nameof(effectiveTo));
        }

        return context.SurveyServicePrices
            .AsNoTracking()
            .AnyAsync(price =>
                    price.SurveyServiceId == surveyServiceId &&
                    price.PricePerPole != null &&
                    (!excludingPriceId.HasValue ||
                     price.Id != excludingPriceId.Value) &&
                    (!effectiveTo.HasValue ||
                     price.EffectiveFrom < effectiveTo.Value) &&
                    (!price.EffectiveTo.HasValue ||
                     effectiveFrom < price.EffectiveTo.Value),
                cancellationToken);
    }

    private async Task<IReadOnlyList<PriceRow>> LoadPricesAsync(
        Guid? surveyServiceId,
        CancellationToken cancellationToken)
    {
        return await context.SurveyServicePrices
            .AsNoTracking()
            .Where(price =>
                !surveyServiceId.HasValue ||
                price.SurveyServiceId == surveyServiceId.Value)
            .OrderByDescending(price => price.EffectiveFrom)
            .ThenByDescending(price => price.Id)
            .Select(price => new PriceRow(
                price.Id,
                price.SurveyServiceId,
                price.PricePerPole,
                price.PricePerHa,
                price.Currency,
                price.EffectiveFrom,
                price.EffectiveTo,
                price.CreatedBy,
                price.CreatedAt,
                price.MappingPricePerPole,
                price.PlantHealthPricePerPole))
            .ToListAsync(cancellationToken);
    }

    private static SurveyServicePriceHistoryItem ToHistoryItem(PriceRow price) =>
        new(
            price.Id,
            price.SurveyServiceId,
            price.PricePerPole?.Amount,
            price.PricePerHa,
            price.Currency,
            price.EffectiveFrom,
            price.EffectiveTo,
            price.CreatedBy,
            price.CreatedAt,
            price.MappingPricePerPole, price.PlantHealthPricePerPole);

    private static void EnsureAtMostOneEffectivePrice(
        IReadOnlyCollection<PriceRow> prices,
        DateTimeOffset evaluatedAt)
    {
        var duplicateServiceId = prices
            .GroupBy(price => price.SurveyServiceId)
            .FirstOrDefault(group => group.Count() > 1)?.Key;
        if (duplicateServiceId.HasValue)
        {
            throw new InvalidOperationException(
                $"Survey service '{duplicateServiceId}' has overlapping per-pole prices at '{evaluatedAt:O}'.");
        }
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value == default || value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException(
                "Timestamp must be a non-default UTC value.",
                parameterName);
        }
    }

    private sealed record ServiceRow(
        Guid Id,
        string Code,
        string Name,
        string Description,
        SurveyServiceType ServiceType,
        SurveyServiceStatus Status,
        uint Version,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    private sealed record PriceRow(
        Guid Id,
        Guid SurveyServiceId,
        PricePerPole? PricePerPole,
        decimal? PricePerHa,
        string Currency,
        DateTimeOffset EffectiveFrom,
        DateTimeOffset? EffectiveTo,
        Guid CreatedBy,
        DateTimeOffset CreatedAt,
        decimal? MappingPricePerPole = null,
        decimal? PlantHealthPricePerPole = null);
}
