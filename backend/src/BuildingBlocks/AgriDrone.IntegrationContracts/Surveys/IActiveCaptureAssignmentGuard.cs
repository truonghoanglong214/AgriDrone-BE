namespace AgriDrone.IntegrationContracts.Surveys;

public interface IActiveCaptureAssignmentGuard
{
    Task<bool> HasInFlightCaptureAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default);

    Task<bool> HasInFlightCaptureForManagerAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}

public interface IActiveManagerAssignmentGuard
{
    Task<bool> HasActiveUncheckedOutOrderAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default);
}
