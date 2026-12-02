using System.Data;
using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Modules.Missions.Infrastructure.Persistence;

internal sealed class ComboInferencePolicyPersistence(
    MissionsDbContext dbContext,
    IAuditWriter auditWriter) : IComboInferencePolicyPersistence
{
    public async Task<Result<T>> ExecuteSerializableAsync<T>(
        Func<IComboInferencePolicySession, CancellationToken, Task<Result<T>>> operation,
        CancellationToken cancellationToken)
    {
        await using var tx = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        try
        {
            var session = new Session(dbContext, auditWriter);
            var result = await operation(session, cancellationToken);
            if (result.IsSuccess)
            {
                await tx.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.SerializationFailure
            or PostgresErrorCodes.DeadlockDetected
            or PostgresErrorCodes.LockNotAvailable)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Result.Failure<T>(AppError.Conflict(
                "ComboInferencePolicy.ConcurrencyConflict",
                "COMBO inference policy was modified concurrently; please reload and retry."));
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private sealed class Session(MissionsDbContext dbContext, IAuditWriter auditWriter) : IComboInferencePolicySession
    {
        public Task<List<AiModelVersion>> ListTrackedActiveDiseaseModelsAsync(CancellationToken cancellationToken) =>
            dbContext.AiModelVersions
                .Where(model => model.IsActive && model.ModelType == AiModelType.DiseaseDetection)
                .OrderBy(model => model.CreatedAt)
                .Take(2)
                .ToListAsync(cancellationToken);

        public Task<bool> HasActiveDiseaseJobAsync(CancellationToken cancellationToken) =>
            dbContext.Database.SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1
                    FROM mission.tiling_jobs
                    WHERE kind = {MissionImageJobKinds.Disease}
                      AND status IN ('QUEUED', 'RUNNING')
                ) AS "Value"
                """).SingleAsync(cancellationToken);

        public async Task SaveAndAuditAsync(
            AiModelVersion model,
            Guid actorId,
            Guid correlationId,
            JsonDocument? oldData,
            JsonDocument newData,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            auditWriter.AddSystemAdminAction(
                sink: dbContext,
                actorId: actorId,
                correlationId: correlationId,
                entityType: nameof(AiModelVersion),
                entityId: model.Id,
                action: "UPDATE_COMBO_INFERENCE_POLICY",
                oldData: oldData,
                newData: newData,
                createdAt: now);

            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
