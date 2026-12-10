using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Repositories;

internal sealed class SurveyPricingConfigRepository(SurveysDbContext dbContext)
    : ISurveyPricingConfigRepository
{
    public Task<SurveyPricingConfig?> GetLatestAsync(CancellationToken cancellationToken = default) =>
        dbContext.SurveyPricingConfigs
            .OrderByDescending(x => x.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SurveyPricingConfig>> GetHistoryAsync(
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var capped = Math.Clamp(limit, 1, 100);
        return await dbContext.SurveyPricingConfigs
            .AsNoTracking()
            .OrderByDescending(x => x.VersionNumber)
            .Take(capped)
            .ToListAsync(cancellationToken);
    }

    public void Add(SurveyPricingConfig config) =>
        dbContext.SurveyPricingConfigs.Add(config);
}

