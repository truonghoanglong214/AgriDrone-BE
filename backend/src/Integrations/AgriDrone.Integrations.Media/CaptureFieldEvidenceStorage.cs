using System.Security.Cryptography;
using System.Text;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgriDrone.Integrations.Media;

internal sealed class CaptureFieldEvidenceStorage(
    IObjectStorage storage,
    IObjectStorageWriter writer,
    IOptions<MinioStorageOptions> options,
    ILogger<CaptureFieldEvidenceStorage> logger)
    : ICaptureFieldEvidenceStorage
{
    private const string ImageInvalidCode = "FIELD_CHECKIN_IMAGE_INVALID";
    private const string HashMismatchCode = "FIELD_CHECKIN_HASH_MISMATCH";

    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public async Task<Result<CaptureFieldEvidenceUploadResult>> UploadAsync(
        Guid tenantId,
        Guid orderId,
        Guid attemptId,
        Stream content,
        string expectedSha256,
        int maxFileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(orderId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(attemptId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileSizeBytes);

        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int bytesRead;
        while ((bytesRead = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + bytesRead > maxFileSizeBytes)
            {
                return Result.Failure<CaptureFieldEvidenceUploadResult>(
                    AppError.Validation(
                        ImageInvalidCode,
                        $"Dung lượng ảnh check-in vượt quá giới hạn {maxFileSizeBytes} bytes theo chính sách."));
            }

            await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken);
        }

        if (buffer.Length == 0)
        {
            return Result.Failure<CaptureFieldEvidenceUploadResult>(
                AppError.Validation(
                    ImageInvalidCode,
                    "Tệp ảnh check-in không được rỗng."));
        }

        var bytes = buffer.ToArray();
        if (!TryDetectSupportedImageFormat(bytes, out var contentType, out var extension))
        {
            return Result.Failure<CaptureFieldEvidenceUploadResult>(
                AppError.Validation(
                    ImageInvalidCode,
                    "Ảnh check-in chỉ hỗ trợ định dạng JPEG hoặc PNG hợp lệ."));
        }

        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var normalizedExpected = expectedSha256?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalizedExpected.Length != 64 ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualSha256),
                Encoding.ASCII.GetBytes(normalizedExpected)))
        {
            return Result.Failure<CaptureFieldEvidenceUploadResult>(
                AppError.Validation(
                    HashMismatchCode,
                    "SHA-256 ảnh tải lên không khớp với mã băm từ thiết bị."));
        }

        buffer.Position = 0;
        var objectKey = $"{Prefix(tenantId, orderId, attemptId)}{Guid.NewGuid():N}{extension}";
        await writer.UploadAsync(objectKey, buffer, buffer.Length, contentType, cancellationToken);

        return Result.Success(new CaptureFieldEvidenceUploadResult(
            objectKey,
            contentType,
            bytes.LongLength,
            actualSha256));
    }

    public async Task<bool> ExistsAsync(
        Guid tenantId,
        Guid orderId,
        Guid attemptId,
        string reference,
        int maxFileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty ||
            orderId == Guid.Empty ||
            attemptId == Guid.Empty ||
            maxFileSizeBytes <= 0 ||
            string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        var normalized = reference.Trim();
        var prefix = Prefix(tenantId, orderId, attemptId);
        if (!normalized.StartsWith(prefix, StringComparison.Ordinal) ||
            normalized.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var keySuffix = normalized[prefix.Length..];
        if (keySuffix.Length == 0 ||
            keySuffix.Contains('/', StringComparison.Ordinal) ||
            (!keySuffix.EndsWith(".jpg", StringComparison.Ordinal) &&
             !keySuffix.EndsWith(".png", StringComparison.Ordinal)))
        {
            return false;
        }

        var info = await storage.GetInfoAsync(normalized, cancellationToken);
        return info is not null && info.FileSizeBytes > 0 && info.FileSizeBytes <= maxFileSizeBytes;
    }

    public async Task DeleteBestEffortAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return;
        }

        try
        {
            await storage.DeleteAsync(reference.Trim(), cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to delete orphaned capture field evidence object {ObjectReference} from MinIO",
                reference);
        }
    }

    public Task<Uri> GetDownloadUriAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        return storage.CreateDownloadUriAsync(reference.Trim(), TimeSpan.FromMinutes(10), cancellationToken);
    }

    private string Prefix(Guid tenantId, Guid orderId, Guid attemptId) =>
        $"minio://{options.Value.Bucket}/capture-field-evidence/{tenantId:D}/{orderId:D}/{attemptId:D}/";

    private static bool TryDetectSupportedImageFormat(
        byte[] bytes,
        out string contentType,
        out string extension)
    {
        if (bytes.Length >= PngHeader.Length &&
            bytes.AsSpan(0, PngHeader.Length).SequenceEqual(PngHeader))
        {
            contentType = "image/png";
            extension = ".png";
            return true;
        }

        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF &&
            bytes[1] == 0xD8 &&
            bytes[2] == 0xFF)
        {
            contentType = "image/jpeg";
            extension = ".jpg";
            return true;
        }

        contentType = string.Empty;
        extension = string.Empty;
        return false;
    }
}
