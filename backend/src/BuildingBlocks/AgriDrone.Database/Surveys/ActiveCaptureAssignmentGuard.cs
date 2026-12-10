using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Surveys.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class ActiveCaptureAssignmentGuard(AgriDroneSchemaDbContext db)
    : IActiveCaptureAssignmentGuard, IActiveManagerAssignmentGuard
{
    public async Task<bool> HasInFlightCaptureAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default)
    {
        var hasInFlightAttempt = await db.Set<CaptureAttempt>()
            .AsNoTracking()
            .AnyAsync(attempt =>
                attempt.Status == CaptureAttemptStatus.InFlight &&
                db.Set<SurveyOrder>().Any(order =>
                    order.Id == attempt.OrderId &&
                    order.TenantId == tenantId &&
                    order.FarmId == farmId),
                cancellationToken);

        if (hasInFlightAttempt)
        {
            return true;
        }

        return await db.Set<DroneMission>()
            .AsNoTracking()
            .AnyAsync(mission =>
                mission.FarmId == farmId &&
                mission.TenantId == tenantId &&
                mission.Status == MissionStatus.InFlight,
                cancellationToken);
    }

    public async Task<bool> HasInFlightCaptureForManagerAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default)
    {
        return await (
            from assignment in db.Set<SurveyOrderManagerAssignment>().AsNoTracking()
            join attempt in db.Set<CaptureAttempt>().AsNoTracking()
                on assignment.SurveyOrderId equals attempt.OrderId
            where assignment.SystemManagerProfileId == systemManagerProfileId &&
                  (assignment.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                   assignment.Status == SurveyOrderManagerAssignmentStatus.Accepted) &&
                  attempt.Status == CaptureAttemptStatus.InFlight
            select attempt.Id)
            .AnyAsync(cancellationToken);
    }

    public Task<bool> HasActiveUncheckedOutOrderAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default) =>
        db.Set<SurveyOrderManagerAssignment>()
            .AsNoTracking()
            .AnyAsync(assignment =>
                assignment.SystemManagerProfileId == systemManagerProfileId &&
                (assignment.Status == SurveyOrderManagerAssignmentStatus.Assigned ||
                 assignment.Status == SurveyOrderManagerAssignmentStatus.Accepted),
                cancellationToken);
}
