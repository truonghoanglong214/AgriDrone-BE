using AgriDrone.IntegrationContracts.Surveys;

namespace AgriDrone.Modules.Missions.Infrastructure.Queries;

internal sealed class SurveyOrderOperationalContextUnavailableException
    : Exception
{
}

internal sealed class UnavailableSurveyOrderOperationalContextQuery
    : ISurveyOrderOperationalContextV3Query
{
    Task<SurveyOrderOperationalContextV3?> ISurveyOrderOperationalContextV3Query.GetAsync(
        Guid surveyOrderId, string requestedMissionPurpose,
        CancellationToken cancellationToken) =>
        Task.FromException<SurveyOrderOperationalContextV3?>(
            new SurveyOrderOperationalContextUnavailableException());
}
