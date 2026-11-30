using AgriDrone.Modules.Farms.Domain.Boundaries;
using AgriDrone.Modules.Farms.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Farms.Infrastructure.Repositories;

internal sealed class BoundaryExceptionRepository(FarmsDbContext context)
    : IBoundaryExceptionRepository
{
    public Task<BoundaryException?> GetByIdAsync(
        Guid tenantId,
        Guid exceptionId,
        CancellationToken cancellationToken = default)
        => context.BoundaryExceptions.SingleOrDefaultAsync(
            boundaryException => boundaryException.TenantId == tenantId &&
                                 boundaryException.Id == exceptionId,
            cancellationToken);

    public Task<BoundaryException?> GetUnresolvedBySourceAsync(
        Guid farmBoundaryVersionId,
        BoundaryExceptionSource source,
        string sourceReferenceId,
        CancellationToken cancellationToken = default)
        => context.BoundaryExceptions.FirstOrDefaultAsync(
            boundaryException => boundaryException.FarmBoundaryVersionId == farmBoundaryVersionId &&
                                 boundaryException.Source == source &&
                                 boundaryException.SourceReferenceId == sourceReferenceId &&
                                 boundaryException.State != BoundaryExceptionState.Resolved,
            cancellationToken);

    public Task<bool> HasUnresolvedSourceAsync(
        Guid farmBoundaryVersionId,
        BoundaryExceptionSource source,
        string sourceReferenceId,
        CancellationToken cancellationToken = default)
        => context.BoundaryExceptions.AnyAsync(
            boundaryException => boundaryException.FarmBoundaryVersionId == farmBoundaryVersionId &&
                                 boundaryException.Source == source &&
                                 boundaryException.SourceReferenceId == sourceReferenceId &&
                                 boundaryException.State != BoundaryExceptionState.Resolved,
            cancellationToken);

    public async Task<IReadOnlyList<BoundaryException>> ListByFarmAsync(
        Guid tenantId,
        Guid farmId,
        Guid managerProfileId,
        Guid? surveyOrderId,
        BoundaryExceptionState? state = null,
        CancellationToken cancellationToken = default)
    {
        var query = context.BoundaryExceptions.FromSqlInterpolated($"""
            SELECT item.*, item.xmin
            FROM farm.boundary_exceptions item
            LEFT JOIN mission.drone_missions mission
              ON mission.id = item.mission_id AND mission.farm_id = item.farm_id
             AND mission.tenant_id = item.tenant_id
            LEFT JOIN survey.survey_orders survey_order
              ON survey_order.id = COALESCE(item.survey_order_id, mission.survey_order_id)
             AND survey_order.farm_id = item.farm_id AND survey_order.tenant_id = item.tenant_id
            LEFT JOIN identity.farm_manager_assignments assignment
              ON assignment.farm_id = item.farm_id AND assignment.tenant_id = item.tenant_id
             AND assignment.ended_at IS NULL
            WHERE item.tenant_id = {tenantId} AND item.farm_id = {farmId}
              AND (item.mission_id IS NULL OR mission.id IS NOT NULL)
              AND (item.survey_order_id IS NULL OR item.mission_id IS NULL OR item.survey_order_id = mission.survey_order_id)
              AND ({surveyOrderId}::uuid IS NULL OR survey_order.id = {surveyOrderId}::uuid)
              AND COALESCE(survey_order.assigned_system_manager_profile_id, assignment.system_manager_profile_id) = {managerProfileId}
            """).AsNoTracking();

        if (state.HasValue)
        {
            query = query.Where(b => b.State == state.Value);
        }

        return await query
            .OrderByDescending(b => b.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public void Add(BoundaryException boundaryException)
    {
        ArgumentNullException.ThrowIfNull(boundaryException);
        context.BoundaryExceptions.Add(boundaryException);
    }

    public void Update(BoundaryException boundaryException)
    {
        ArgumentNullException.ThrowIfNull(boundaryException);
        context.BoundaryExceptions.Update(boundaryException);
    }
}
