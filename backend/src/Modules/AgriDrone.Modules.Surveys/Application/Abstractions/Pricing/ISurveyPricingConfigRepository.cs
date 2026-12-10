using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;

public interface ISurveyPricingConfigRepository
{
    Task<SurveyPricingConfig?> GetLatestAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SurveyPricingConfig>> GetHistoryAsync(int limit = 20, CancellationToken cancellationToken = default);
    void Add(SurveyPricingConfig config);
}

