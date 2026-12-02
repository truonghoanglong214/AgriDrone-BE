using System.Text.Json;
using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Missions.Application.Abstractions.Processing;

internal interface IComboInferencePolicyPersistence
{
    Task<Result<T>> ExecuteSerializableAsync<T>(
        Func<IComboInferencePolicySession, CancellationToken, Task<Result<T>>> operation,
        CancellationToken cancellationToken);
}

internal interface IComboInferencePolicySession
{
    Task<List<AiModelVersion>> ListTrackedActiveDiseaseModelsAsync(CancellationToken cancellationToken);

    Task<bool> HasActiveDiseaseJobAsync(CancellationToken cancellationToken);

    Task SaveAndAuditAsync(
        AiModelVersion model,
        Guid actorId,
        Guid correlationId,
        JsonDocument? oldData,
        JsonDocument newData,
        DateTimeOffset now,
        CancellationToken cancellationToken);
}
