namespace AgriDrone.SharedKernel.Application.Abstractions;

public interface IManagerDeadlineEvidenceStorage
{
    Task<DeadlineEvidenceUploadResult> UploadAsync(
        Guid tenantId,
        Guid orderId,
        Stream content,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        Guid tenantId,
        Guid orderId,
        string reference,
        CancellationToken cancellationToken = default);

    Task<Uri> GetDownloadUriAsync(
        string reference,
        CancellationToken cancellationToken = default);
}

public sealed record DeadlineEvidenceUploadResult(
    string EvidenceReference,
    string ContentType,
    long SizeBytes);
