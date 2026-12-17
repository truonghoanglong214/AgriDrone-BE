using AgriDrone.Modules.Surveys.Application.Abstractions.Pricing;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Surveys.Infrastructure.Persistence.Repositories;

internal sealed class SurveyPricingConfigRepository(SurveysDbContext dbContext)
    : ISurveyPricingConfigRepository
{
    public Task<SurveyPricingConfig?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.SurveyPricingConfigs
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<SurveyPricingConfig?> GetLatestAsync(CancellationToken cancellationToken = default) =>
        dbContext.SurveyPricingConfigs
            .OrderByDescending(x => x.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<SurveyPricingConfig?> GetLatestBySectionAsync(
        string changedSection,
        CancellationToken cancellationToken = default) =>
        dbContext.SurveyPricingConfigs
            .AsNoTracking()
            .Where(x => x.ChangedSection == changedSection || x.ChangedSection == SurveyPricingConfig.SectionAll)
            .OrderByDescending(x => x.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SurveyPricingConfig>> GetHistoryAsync(
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var take = Math.Clamp(limit, 1, 100);
        return await dbContext.SurveyPricingConfigs
            .AsNoTracking()
            .OrderByDescending(x => x.VersionNumber)
            .Take(take)
            .ToArrayAsync(cancellationToken);
    }

    public void Add(SurveyPricingConfig config) => dbContext.SurveyPricingConfigs.Add(config);
}
