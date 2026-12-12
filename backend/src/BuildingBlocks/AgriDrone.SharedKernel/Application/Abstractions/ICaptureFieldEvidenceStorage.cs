using AgriDrone.SharedKernel.Application;

namespace AgriDrone.SharedKernel.Application.Abstractions;

public interface ICaptureFieldEvidenceStorage
{
    Task<Result<CaptureFieldEvidenceUploadResult>> UploadAsync(
        Guid tenantId,
        Guid orderId,
        Guid attemptId,
        Stream content,
        string expectedSha256,
        int maxFileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        Guid tenantId,
        Guid orderId,
        Guid attemptId,
        string reference,
        int maxFileSizeBytes,
        CancellationToken cancellationToken = default);

    Task DeleteBestEffortAsync(
        string reference,
        CancellationToken cancellationToken = default);

    Task<Uri> GetDownloadUriAsync(
        string reference,
        CancellationToken cancellationToken = default);
}

public sealed record CaptureFieldEvidenceUploadResult(
    string ObjectKey,
    string ContentType,
    long FileSizeBytes,
    string Sha256);
