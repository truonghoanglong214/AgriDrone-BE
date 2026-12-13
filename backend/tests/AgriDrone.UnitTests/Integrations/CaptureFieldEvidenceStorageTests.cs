using System.Security.Cryptography;
using AgriDrone.Integrations.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.SharedKernel.Application;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace AgriDrone.UnitTests.Integrations;

public sealed class CaptureFieldEvidenceStorageTests
{
    private static readonly byte[] ValidJpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] ValidPngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01];
    private static readonly byte[] PdfBytes = [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34];

    [Fact]
    public async Task UploadAcceptsValidJpegAndPngWithMatchingSha256()
    {
        var storageStub = new StubObjectStorage();
        var writerStub = new RecordingObjectStorageWriter();
        var logger = new RecordingLogger();
        var sut = CreateSut(storageStub, writerStub, logger);

        var tenantId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();

        var jpegSha256Upper = Convert.ToHexString(SHA256.HashData(ValidJpegBytes));
        await using var jpegStream = new MemoryStream(ValidJpegBytes);
        var jpegResult = await sut.UploadAsync(
            tenantId,
            orderId,
            attemptId,
            jpegStream,
            jpegSha256Upper,
            maxFileSizeBytes: 5_242_880);

        Assert.True(jpegResult.IsSuccess);
        Assert.StartsWith(
            $"minio://agridrone-test/capture-field-evidence/{tenantId:D}/{orderId:D}/{attemptId:D}/",
            jpegResult.Value.ObjectKey,
            StringComparison.Ordinal);
        Assert.EndsWith(".jpg", jpegResult.Value.ObjectKey, StringComparison.Ordinal);
        Assert.Equal("image/jpeg", jpegResult.Value.ContentType);
        Assert.Equal(ValidJpegBytes.LongLength, jpegResult.Value.FileSizeBytes);
        Assert.Equal(jpegSha256Upper.ToLowerInvariant(), jpegResult.Value.Sha256);

        var pngSha256 = Convert.ToHexStringLower(SHA256.HashData(ValidPngBytes));
        await using var pngStream = new MemoryStream(ValidPngBytes);
        var pngResult = await sut.UploadAsync(
            tenantId,
            orderId,
            attemptId,
            pngStream,
            pngSha256,
            maxFileSizeBytes: 5_242_880);

        Assert.True(pngResult.IsSuccess);
        Assert.EndsWith(".png", pngResult.Value.ObjectKey, StringComparison.Ordinal);
        Assert.Equal("image/png", pngResult.Value.ContentType);
        Assert.Equal(2, writerStub.Uploads.Count);

        storageStub.NextInfo = new StoredObjectInfo(
            jpegResult.Value.ObjectKey,
            "minio",
            jpegResult.Value.ObjectKey,
            "image/jpeg",
            ValidJpegBytes.LongLength,
            "SHA-256",
            jpegResult.Value.Sha256);

        Assert.True(await sut.ExistsAsync(tenantId, orderId, attemptId, jpegResult.Value.ObjectKey, 5_242_880));
        Assert.False(await sut.ExistsAsync(tenantId, orderId, attemptId, $"{jpegResult.Value.ObjectKey}/../evil.jpg", 5_242_880));
    }

    [Fact]
    public async Task UploadRejectsPdfAndSpoofedBytesWithoutCallingObjectStorageWriter()
    {
        var storageStub = new StubObjectStorage();
        var writerStub = new RecordingObjectStorageWriter();
        var sut = CreateSut(storageStub, writerStub, new RecordingLogger());

        var pdfSha = Convert.ToHexStringLower(SHA256.HashData(PdfBytes));
        await using var pdfStream = new MemoryStream(PdfBytes);
        var pdfResult = await sut.UploadAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            pdfStream,
            pdfSha,
            5_242_880);

        Assert.True(pdfResult.IsFailure);
        Assert.Equal(ErrorType.Validation, pdfResult.Error.Type);
        Assert.Equal("FIELD_CHECKIN_IMAGE_INVALID", pdfResult.Error.Code);

        var spoofedBytes = "not-really-a-jpeg-file"u8.ToArray();
        var spoofedSha = Convert.ToHexStringLower(SHA256.HashData(spoofedBytes));
        await using var spoofedStream = new MemoryStream(spoofedBytes);
        var spoofedResult = await sut.UploadAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            spoofedStream,
            spoofedSha,
            5_242_880);

        Assert.True(spoofedResult.IsFailure);
        Assert.Equal("FIELD_CHECKIN_IMAGE_INVALID", spoofedResult.Error.Code);
        Assert.Empty(writerStub.Uploads);
    }

    [Fact]
    public async Task UploadRejectsOversizedPayloadBasedOnPolicyLimit()
    {
        var writerStub = new RecordingObjectStorageWriter();
        var sut = CreateSut(new StubObjectStorage(), writerStub, new RecordingLogger());

        var payload = new byte[1025];
        Array.Copy(ValidJpegBytes, payload, ValidJpegBytes.Length);
        var sha = Convert.ToHexStringLower(SHA256.HashData(payload));

        await using var stream = new MemoryStream(payload);
        var result = await sut.UploadAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            stream,
            sha,
            maxFileSizeBytes: 1024);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("FIELD_CHECKIN_IMAGE_INVALID", result.Error.Code);
        Assert.Empty(writerStub.Uploads);
    }

    [Fact]
    public async Task UploadRejectsMismatchedSha256BeforeUploadingToMinio()
    {
        var writerStub = new RecordingObjectStorageWriter();
        var sut = CreateSut(new StubObjectStorage(), writerStub, new RecordingLogger());

        await using var stream = new MemoryStream(ValidJpegBytes);
        var wrongSha = new string('0', 64);

        var result = await sut.UploadAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            stream,
            wrongSha,
            maxFileSizeBytes: 5_242_880);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("FIELD_CHECKIN_HASH_MISMATCH", result.Error.Code);
        Assert.Empty(writerStub.Uploads);
    }

    [Fact]
    public async Task DeleteBestEffortSwallowsStorageExceptionAndLogsWarning()
    {
        var storageStub = new StubObjectStorage
        {
            DeleteException = new InvalidOperationException("MinIO unavailable")
        };
        var logger = new RecordingLogger();
        var sut = CreateSut(storageStub, new RecordingObjectStorageWriter(), logger);

        await sut.DeleteBestEffortAsync("minio://agridrone-test/capture-field-evidence/a/b/c/photo.jpg");

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    private static CaptureFieldEvidenceStorage CreateSut(
        IObjectStorage storage,
        IObjectStorageWriter writer,
        ILogger<CaptureFieldEvidenceStorage> logger) =>
        new(
            storage,
            writer,
            Options.Create(new MinioStorageOptions
            {
                Enabled = true,
                Bucket = "agridrone-test"
            }),
            logger);

    private sealed class RecordingObjectStorageWriter : IObjectStorageWriter
    {
        public List<(string StorageUri, long Length, string MimeType)> Uploads { get; } = [];

        public Task UploadAsync(
            string storageUri,
            Stream content,
            long length,
            string mimeType,
            CancellationToken cancellationToken = default)
        {
            Uploads.Add((storageUri, length, mimeType));
            return Task.CompletedTask;
        }
    }

    private sealed class StubObjectStorage : IObjectStorage
    {
        public StoredObjectInfo? NextInfo { get; set; }
        public Exception? DeleteException { get; set; }

        public Task<ObjectUploadSession> CreateUploadSessionAsync(
            ObjectUploadRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<StoredObjectInfo?> GetInfoAsync(
            string storageUri,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(NextInfo);

        public Task ReadAsync(
            string storageUri,
            Func<Stream, CancellationToken, Task> reader,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Uri> CreateDownloadUriAsync(
            string storageUri,
            TimeSpan lifetime,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new Uri("https://minio.local/presigned"));

        public Task DeleteAsync(
            string storageUri,
            CancellationToken cancellationToken = default)
        {
            if (DeleteException is not null)
            {
                throw DeleteException;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<CaptureFieldEvidenceStorage>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }
}
