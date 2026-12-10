using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.SharedKernel.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace AgriDrone.Integrations.Media;

internal sealed class ManagerDeadlineEvidenceStorage(
    IObjectStorage storage,
    IObjectStorageWriter writer,
    IOptions<MinioStorageOptions> options)
    : IManagerDeadlineEvidenceStorage
{
    private const int MaxSizeBytes = 5 * 1024 * 1024;
    private static readonly byte[] PngHeader = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly byte[] PdfHeader = [0x25, 0x50, 0x44, 0x46, 0x2D];

    public async Task<DeadlineEvidenceUploadResult> UploadAsync(
        Guid tenantId,
        Guid orderId,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        await using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length == 0 || buffer.Length > MaxSizeBytes)
        {
            throw new ArgumentException("Tệp minh chứng không được rỗng và không vượt quá 5 MB.");
        }

        var bytes = buffer.ToArray();
        var (mimeType, extension) = DetectSupportedFormat(bytes);

        buffer.Position = 0;
        var reference = $"{Prefix(tenantId, orderId)}{Guid.NewGuid():N}{extension}";
        await writer.UploadAsync(reference, buffer, buffer.Length, mimeType, cancellationToken);

        return new DeadlineEvidenceUploadResult(reference, mimeType, bytes.LongLength);
    }

    public async Task<bool> ExistsAsync(
        Guid tenantId,
        Guid orderId,
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        var normalized = reference.Trim();
        var prefix = Prefix(tenantId, orderId);
        if (!normalized.StartsWith(prefix, StringComparison.Ordinal) ||
            normalized.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var keySuffix = normalized[prefix.Length..];
        if (keySuffix.Length == 0 ||
            (!keySuffix.EndsWith(".png", StringComparison.Ordinal) &&
             !keySuffix.EndsWith(".jpg", StringComparison.Ordinal) &&
             !keySuffix.EndsWith(".pdf", StringComparison.Ordinal)))
        {
            return false;
        }

        var info = await storage.GetInfoAsync(normalized, cancellationToken);
        return info is not null && info.FileSizeBytes is > 0 and <= MaxSizeBytes;
    }

    public Task<Uri> GetDownloadUriAsync(
        string reference,
        CancellationToken cancellationToken = default) =>
        storage.CreateDownloadUriAsync(reference, TimeSpan.FromMinutes(10), cancellationToken);

    private string Prefix(Guid tenantId, Guid orderId) =>
        $"minio://{options.Value.Bucket}/deadline-overrun-evidence/{tenantId:D}/{orderId:D}/";

    private static (string MimeType, string Extension) DetectSupportedFormat(byte[] bytes)
    {
        if (bytes.Length >= PngHeader.Length &&
            bytes.AsSpan(0, PngHeader.Length).SequenceEqual(PngHeader))
        {
            return ("image/png", ".png");
        }

        if (bytes.Length >= 3 &&
            bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255)
        {
            return ("image/jpeg", ".jpg");
        }

        if (bytes.Length >= PdfHeader.Length &&
            bytes.AsSpan(0, PdfHeader.Length).SequenceEqual(PdfHeader))
        {
            return ("application/pdf", ".pdf");
        }

        throw new ArgumentException("Tệp minh chứng chỉ hỗ trợ định dạng ảnh PNG, JPEG hoặc PDF.");
    }
}
