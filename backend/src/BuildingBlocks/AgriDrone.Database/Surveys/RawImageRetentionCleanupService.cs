using System.Text.Json;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Domain.Media;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Missions.Domain.Observations;
using AgriDrone.Modules.Surveys.Application.Features.Pricing.EstimateSurveyPricingV3;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgriDrone.Database.Surveys;

public sealed class RawImageRetentionOptions
{
    public const string SectionName = "RawImageRetention";

    public bool Enabled { get; set; } = true;
    public int SweepIntervalHours { get; set; } = 6;
    public int BatchSize { get; set; } = 100;
    public int StartupDelaySeconds { get; set; } = 30;
}

public sealed record RawImageCleanupSweepResult(
    int InspectedOrders,
    int DeletedAssets,
    long FreedBytes,
    int SkippedDueToError);

/// <summary>
/// Tự động dọn ảnh RAW / video RAW dung lượng lớn trên MinIO cho các đơn khảo sát V3 đã hoàn thành
/// quá thời hạn giữ ảnh gốc (rawImageRetentionDays = max(healthClaimWindowDays, mapClaimWindowDays))
/// và không có khiếu nại chất lượng đang mở.
/// TUYỆT ĐỐI KHÔNG xóa ảnh chẩn đoán bệnh (MissionPlantObservation.EvidenceMediaId), ảnh đã xử lý
/// (ProcessedImage), thumbnail hoặc lịch sử bệnh của các trụ.
/// </summary>
public sealed class RawImageRetentionCleanupProcessor(
    AgriDroneSchemaDbContext db,
    IObjectStorage objectStorage,
    IOptions<RawImageRetentionOptions> retentionOptions,
    IOptions<SurveyPricingEstimateOptions> fallbackPricingOptions,
    TimeProvider timeProvider,
    ILogger<RawImageRetentionCleanupProcessor> logger)
{
    public static int ResolveOrderRetentionDays(
        int? snapshotHealthDays,
        int? snapshotMapDays,
        int? snapshotClaimWindowDays,
        int defaultRetentionDays)
    {
        var pinnedMax = Math.Max(snapshotHealthDays ?? 0, snapshotMapDays ?? 0);
        if (pinnedMax > 0)
            return pinnedMax;

        if (snapshotClaimWindowDays is > 0)
            return snapshotClaimWindowDays.Value;

        return Math.Max(1, defaultRetentionDays);
    }

    public async Task<RawImageCleanupSweepResult> RunSweepAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var batchSize = Math.Clamp(retentionOptions.Value.BatchSize, 1, 500);

        var latestPricing = await db.Set<SurveyPricingConfig>()
            .AsNoTracking()
            .OrderByDescending(c => c.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

        var defaultRetentionDays = latestPricing?.RawImageRetentionDays
            ?? fallbackPricingOptions.Value.RawImageRetentionDays;

        // 1. Tìm các đơn V3 đã Completed và không có QualityRefundCase đang mở (Submitted / Approved)
        var openComplaintOrderIds = await db.Set<QualityRefundCase>()
            .AsNoTracking()
            .Where(c => c.Status == QualityRefundStatus.Submitted || c.Status == QualityRefundStatus.Approved)
            .Select(c => c.SurveyOrderId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var candidateOrders = await (
            from order in db.Set<SurveyOrder>().AsNoTracking()
            join snapshot in db.Set<SurveyOrderCommercialSnapshot>().AsNoTracking()
                on order.Id equals snapshot.SurveyOrderId into snapshotJoin
            from commercial in snapshotJoin.DefaultIfEmpty()
            where order.Scope == ContractScope.V3
                  && order.Status == SurveyOrderStatus.Completed
                  && !openComplaintOrderIds.Contains(order.Id)
            select new
            {
                order.Id,
                order.UpdatedAt,
                HealthDays = commercial == null ? null : commercial.HealthClaimWindowDays,
                MapDays = commercial == null ? null : commercial.MapClaimWindowDays,
                ClaimWindowDays = commercial == null ? (int?)null : commercial.ClaimWindowDays
            })
            .ToListAsync(cancellationToken);

        var expiredOrderIds = candidateOrders
            .Where(o =>
            {
                var retentionDays = ResolveOrderRetentionDays(
                    o.HealthDays,
                    o.MapDays,
                    o.ClaimWindowDays,
                    defaultRetentionDays);
                return o.UpdatedAt.AddDays(retentionDays) <= now;
            })
            .Select(o => o.Id)
            .ToArray();

        if (expiredOrderIds.Length == 0)
        {
            return new RawImageCleanupSweepResult(0, 0, 0, 0);
        }

        // 2. Lấy các MediaAsset thuộc đúng vai trò RawImage / RawVideo của các đơn quá hạn,
        //    LOẠI TRỪ tuyệt đối mọi ảnh đang là bằng chứng chẩn đoán bệnh hoặc ProcessedImage/Thumbnail.
        var protectedObservationMediaIds = db.Set<MissionPlantObservation>()
            .AsNoTracking()
            .Where(o => o.EvidenceMediaId != null)
            .Select(o => o.EvidenceMediaId!.Value);

        var protectedProcessedMediaIds = db.Set<MissionMedia>()
            .AsNoTracking()
            .Where(mm => mm.MediaRole != MissionMediaRole.RawImage && mm.MediaRole != MissionMediaRole.RawVideo)
            .Select(mm => mm.MediaId);

        var candidateAssetIds = await (
            from mission in db.Set<DroneMission>().AsNoTracking()
            join mm in db.Set<MissionMedia>().AsNoTracking() on mission.Id equals mm.MissionId
            where mission.SurveyOrderId != null
                  && expiredOrderIds.Contains(mission.SurveyOrderId.Value)
                  && (mm.MediaRole == MissionMediaRole.RawImage || mm.MediaRole == MissionMediaRole.RawVideo)
                  && !protectedObservationMediaIds.Contains(mm.MediaId)
                  && !protectedProcessedMediaIds.Contains(mm.MediaId)
            select mm.MediaId)
            .Distinct()
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (candidateAssetIds.Count == 0)
        {
            return new RawImageCleanupSweepResult(expiredOrderIds.Length, 0, 0, 0);
        }

        var assets = await db.Set<MediaAsset>()
            .Where(a => candidateAssetIds.Contains(a.Id)
                        && a.StorageStatus == MediaStorageStatus.Active
                        && a.DeletedAt == null
                        && a.Provider == "MinIO")
            .ToListAsync(cancellationToken);

        var deletedCount = 0;
        var errorCount = 0;
        long freedBytes = 0;
        var deletedIds = new List<Guid>(assets.Count);

        foreach (var asset in assets)
        {
            if (string.IsNullOrWhiteSpace(asset.Url) ||
                !asset.Url.StartsWith("minio://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                await objectStorage.DeleteAsync(asset.Url, cancellationToken);
                asset.MarkDeleted(now);
                deletedCount++;
                freedBytes += asset.FileSizeBytes ?? 0L;
                deletedIds.Add(asset.Id);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errorCount++;
                logger.LogWarning(
                    ex,
                    "Failed to delete expired raw MediaAsset {MediaAssetId} at {StorageUri} from MinIO.",
                    asset.Id,
                    asset.Url);
            }
        }

        if (deletedCount > 0)
        {
            using var auditPayload = JsonSerializer.SerializeToDocument(new
            {
                deletedCount,
                freedBytes,
                inspectedOrderCount = expiredOrderIds.Length,
                deletedMediaAssetIds = deletedIds
            });

            db.Set<AuditLog>().Add(AuditLog.ForSystemAction(
                Guid.CreateVersion7(),
                "RawImageRetentionCleanup",
                deletedIds[0],
                "RAW_IMAGE_RETENTION_CLEANUP",
                oldData: null,
                auditPayload,
                now));

            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation(
                "RawImageRetentionCleanup deleted {DeletedCount} raw MinIO objects ({FreedBytes} bytes) across {OrderCount} expired completed V3 orders.",
                deletedCount,
                freedBytes,
                expiredOrderIds.Length);
        }

        return new RawImageCleanupSweepResult(expiredOrderIds.Length, deletedCount, freedBytes, errorCount);
    }
}

internal sealed class RawImageRetentionCleanupHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<RawImageRetentionOptions> options,
    IConfiguration configuration,
    ILogger<RawImageRetentionCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opt = options.Value;
        var storageEnabled = configuration.GetValue<bool>("ObjectStorage:Enabled");
        if (!opt.Enabled || !storageEnabled)
        {
            logger.LogInformation(
                "RawImageRetentionCleanupHostedService skipped (RawImageRetention:Enabled={RetentionEnabled}, ObjectStorage:Enabled={StorageEnabled}).",
                opt.Enabled,
                storageEnabled);
            return;
        }

        var startupDelay = TimeSpan.FromSeconds(Math.Clamp(opt.StartupDelaySeconds, 0, 300));
        if (startupDelay > TimeSpan.Zero)
        {
            await Task.Delay(startupDelay, stoppingToken);
        }

        var interval = TimeSpan.FromHours(Math.Clamp(opt.SweepIntervalHours, 1, 168));
        using var timer = new PeriodicTimer(interval);

        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<RawImageRetentionCleanupProcessor>();
                await processor.RunSweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error during RawImageRetentionCleanup sweep.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

