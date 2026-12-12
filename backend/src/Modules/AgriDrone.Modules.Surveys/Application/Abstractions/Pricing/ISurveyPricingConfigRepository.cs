using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;

public interface ISurveyPricingConfigRepository
{
    Task<SurveyPricingConfig?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<SurveyPricingConfig?> GetLatestAsync(CancellationToken cancellationToken = default);
    Task<SurveyPricingConfig?> GetLatestBySectionAsync(string changedSection, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SurveyPricingConfig>> GetHistoryAsync(int limit = 20, CancellationToken cancellationToken = default);
    void Add(SurveyPricingConfig config);
}

public interface ISurveyPricingConfigActorLookup
{
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default);
}
