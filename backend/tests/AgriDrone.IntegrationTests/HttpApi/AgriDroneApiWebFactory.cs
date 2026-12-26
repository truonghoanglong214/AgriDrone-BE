using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Numerics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AgriDrone.Database;
using AgriDrone.Modules.Missions.Application.Abstractions.Media;
using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.Modules.Surveys.Application.Abstractions.Payments;
using AgriDrone.SharedInfrastructure.Authentication;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests.HttpApi;

/// <summary>
/// xUnit collection sharing one isolated HTTP API database and ASP.NET Core host across all 55 HTTP API tests
/// so configuration environment overrides never race across parallel fixtures.
/// </summary>
[CollectionDefinition(Name)]
public sealed class HttpApiTestCollection : ICollectionFixture<AgriDroneApiWebFactory>
{
    public const string Name = "HttpApi";
}

/// <summary>
/// Hosts the real <see cref="Program"/> ASP.NET Core pipeline against an isolated PostgreSQL/PostGIS
/// test database with in-memory test doubles for external S3/AI/payment-gateway I/O.
/// </summary>
public sealed class AgriDroneApiWebFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestJwtSecret = "AgriDrone_V310_IntegrationTests_SuperSecretSigningKey_2026_64Chars!";
    public const string TestJwtIssuer = "AgriDrone.Api";
    public const string TestJwtAudience = "AgriDrone.Clients";
    public const string TestSePayIpnSecret = "test-sepay-ipn-secret-v310";
    public const string TestBucket = "agridrone-media";

    private const string AdminConnection =
        "Host=127.0.0.1;Port=55432;Database=postgres;Username=agridrone_test;Password=agridrone_test";

    public string DatabaseName { get; } = $"agridrone_httpapi_{Guid.NewGuid():N}";
    public string ConnectionString =>
        $"Host=127.0.0.1;Port=55432;Database={DatabaseName};Username=agridrone_test;Password=agridrone_test";

    public FakeApiObjectStorage ObjectStorage { get; } = new();
    public FakeApiMetashapeService MetashapeService { get; } = new();

    private Dictionary<string, string?> BuildConfigurationOverrides() => new(StringComparer.Ordinal)
    {
        ["ConnectionStrings:AgriDrone"] = ConnectionString,
        ["DatabaseInitialization:ApplyMigrationsOnStartup"] = "false",
        ["DatabaseInitialization:ValidateCoreMasterDataOnStartup"] = "true",
        ["Identity:SystemAdminBootstrap:Enabled"] = "false",
        ["Jwt:Secret"] = TestJwtSecret,
        ["Jwt:Issuer"] = TestJwtIssuer,
        ["Jwt:Audience"] = TestJwtAudience,
        ["Jwt:AccessTokenExpirationMinutes"] = "60",
        ["RabbitMq:Enabled"] = "false",
        ["Redis:Enabled"] = "false",
        ["Messaging:Outbox:Enabled"] = "false",
        ["Messaging:Retention:Enabled"] = "false",
        ["Email:Smtp:Enabled"] = "false",
        ["ObjectStorage:Enabled"] = "false",
        ["ObjectStorage:Bucket"] = TestBucket,
        ["SurveyPayments:Enabled"] = "true",
        ["SurveyPayments:Provider"] = "sepay",
        ["SurveyPayments:CallbackToleranceMinutes"] = "15",
        ["SurveyPayments:SessionLifetimeMinutes"] = "15",
        ["SePay:Environment"] = "Sandbox",
        ["SePay:MerchantId"] = "TEST_MERCHANT",
        ["SePay:SecretKey"] = "test-sepay-checkout-secret",
        ["SePay:IpnSecretKey"] = TestSePayIpnSecret,
        ["SePay:SuccessUrl"] = "https://localhost/sepay/success",
        ["SePay:ErrorUrl"] = "https://localhost/sepay/error",
        ["SePay:CancelUrl"] = "https://localhost/sepay/cancel",
        ["SePay:PaymentCodePrefix"] = "AGD",
        ["RateLimiting:V3PublicSurvey:SubmitPermitLimit"] = "500",
        ["RateLimiting:V3PublicSurvey:TrackPermitLimit"] = "500"
    };

    public async Task InitializeAsync()
    {
        await RecreateAndMigrateAsync();

        var overrides = BuildConfigurationOverrides();
        var previousEnv = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in overrides)
        {
            var envKey = key.Replace(":", "__", StringComparison.Ordinal);
            previousEnv[envKey] = Environment.GetEnvironmentVariable(envKey);
            Environment.SetEnvironmentVariable(envKey, value);
        }

        try
        {
            // Force host startup while env overrides are active so top-level Program.cs setup sees test settings.
            _ = Server;
        }
        finally
        {
            foreach (var (envKey, oldValue) in previousEnv)
            {
                Environment.SetEnvironmentVariable(envKey, oldValue);
            }
        }
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        try
        {
            await using var conn = new NpgsqlConnection(AdminConnection);
            await conn.OpenAsync();
            await using (var terminate = conn.CreateCommand())
            {
                terminate.CommandText = $"""
                    SELECT pg_terminate_backend(pid)
                    FROM pg_stat_activity
                    WHERE datname = '{DatabaseName}' AND pid <> pg_backend_pid();
                    """;
                await terminate.ExecuteNonQueryAsync();
            }

            await using var drop = conn.CreateCommand();
            drop.CommandText = $"DROP DATABASE IF EXISTS \"{DatabaseName}\";";
            await drop.ExecuteNonQueryAsync();
        }
        catch
        {
            // Best effort teardown cleanup.
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(BuildConfigurationOverrides());
        });

        builder.ConfigureServices(services =>
        {
            // Remove background workers so HTTP tests run deterministically and DROP DATABASE never blocks.
            services.RemoveAll<IHostedService>();

            services.RemoveAll<IObjectStorage>();
            services.RemoveAll<IObjectStorageWriter>();
            services.RemoveAll<IMultipartObjectStorage>();
            services.AddSingleton<IObjectStorage>(ObjectStorage);
            services.AddSingleton<IObjectStorageWriter>(ObjectStorage);
            services.AddSingleton<IMultipartObjectStorage>(ObjectStorage);

            services.RemoveAll<IMetashapeService>();
            services.AddSingleton<IMetashapeService>(MetashapeService);

            services.RemoveAll<ISurveyPaymentGateway>();
            services.AddSingleton<ISurveyPaymentGateway>(new FakeApiSePayGateway("AGD"));
        });
    }

    public static string CreateAccessToken(
        Guid userId,
        string email,
        string? systemRole = null,
        Guid? tenantId = null,
        Guid? tenantMembershipId = null,
        string? tenantRole = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        if (!string.IsNullOrWhiteSpace(systemRole))
        {
            claims.Add(new Claim(AgriDroneClaimTypes.SystemRole, systemRole));
        }

        if (tenantId is Guid tId && tenantMembershipId is Guid mId && !string.IsNullOrWhiteSpace(tenantRole))
        {
            claims.Add(new Claim(AgriDroneClaimTypes.TenantId, tId.ToString()));
            claims.Add(new Claim(AgriDroneClaimTypes.TenantMembershipId, mId.ToString()));
            claims.Add(new Claim(AgriDroneClaimTypes.TenantRole, tenantRole));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtSecret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: TestJwtIssuer,
            audience: TestJwtAudience,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task RecreateAndMigrateAsync()
    {
        await using (var conn = new NpgsqlConnection(AdminConnection))
        {
            await conn.OpenAsync();
            await using (var terminate = conn.CreateCommand())
            {
                terminate.CommandText = $"""
                    SELECT pg_terminate_backend(pid)
                    FROM pg_stat_activity
                    WHERE datname = '{DatabaseName}' AND pid <> pg_backend_pid();
                    """;
                await terminate.ExecuteNonQueryAsync();
            }

            await using (var drop = conn.CreateCommand())
            {
                drop.CommandText = $"DROP DATABASE IF EXISTS \"{DatabaseName}\";";
                await drop.ExecuteNonQueryAsync();
            }

            await using var create = conn.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{DatabaseName}\";";
            await create.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlDataSourceBuilder(ConnectionString);
        PostgreSqlEnumMappings.ConfigureDataSource(builder);
        await using var dataSource = builder.Build();
        var optionsBuilder = new DbContextOptionsBuilder<AgriDroneSchemaDbContext>();
        AgriDroneSchemaDbContextOptions.Configure(optionsBuilder, dataSource);
        await using var db = new AgriDroneSchemaDbContext(optionsBuilder.Options);
        await db.Database.MigrateAsync();
    }

    public sealed class FakeApiObjectStorage : IObjectStorage, IObjectStorageWriter, IMultipartObjectStorage
    {
        private readonly ConcurrentDictionary<string, StoredEntry> _objects = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, List<MultipartUploadedPart>> _uploads = new(StringComparer.Ordinal);

        public sealed record StoredEntry(byte[] Bytes, string MimeType, string Checksum);

        public void SeedObject(string storageUri, byte[] bytes, string mimeType = "image/jpeg", string? overrideSha256 = null)
        {
            var sha = overrideSha256 ?? Convert.ToHexStringLower(SHA256.HashData(bytes));
            _objects[storageUri] = new StoredEntry(bytes, mimeType, sha);
        }

        public bool RemoveObject(string storageUri) => _objects.TryRemove(storageUri, out _);

        public Task<ObjectUploadSession> CreateUploadSessionAsync(ObjectUploadRequest request, CancellationToken cancellationToken = default)
        {
            var missionPart = request.MissionId.HasValue ? $"{request.MissionId.Value:D}/" : string.Empty;
            var storageUri = $"minio://{TestBucket}/missions/{missionPart}{request.ObjectName}";
            return Task.FromResult(new ObjectUploadSession(
                storageUri,
                new Uri($"https://storage.test.local/upload/{request.MediaAssetId:N}"),
                DateTimeOffset.UtcNow.AddMinutes(15)));
        }

        public Task<StoredObjectInfo?> GetInfoAsync(string storageUri, CancellationToken cancellationToken = default)
        {
            if (!_objects.TryGetValue(storageUri, out var entry))
            {
                return Task.FromResult<StoredObjectInfo?>(null);
            }

            var prefix = $"minio://{TestBucket}/";
            var key = storageUri.StartsWith(prefix, StringComparison.Ordinal) ? storageUri[prefix.Length..] : storageUri;
            return Task.FromResult<StoredObjectInfo?>(new StoredObjectInfo(
                storageUri, "minio", key, entry.MimeType, entry.Bytes.LongLength, "sha256", entry.Checksum));
        }

        public async Task ReadAsync(string storageUri, Func<Stream, CancellationToken, Task> reader, CancellationToken cancellationToken = default)
        {
            if (!_objects.TryGetValue(storageUri, out var entry))
            {
                throw new FileNotFoundException($"Missing fake object: {storageUri}");
            }

            await using var ms = new MemoryStream(entry.Bytes, writable: false);
            await reader(ms, cancellationToken);
        }

        public Task<Uri> CreateDownloadUriAsync(string storageUri, TimeSpan lifetime, CancellationToken cancellationToken = default)
            => Task.FromResult(new Uri($"https://storage.test.local/download/{Uri.EscapeDataString(storageUri)}"));

        public Task DeleteAsync(string storageUri, CancellationToken cancellationToken = default)
        {
            _objects.TryRemove(storageUri, out _);
            return Task.CompletedTask;
        }

        public Task UploadAsync(string storageUri, Stream content, long length, string mimeType, CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            SeedObject(storageUri, ms.ToArray(), mimeType);
            return Task.CompletedTask;
        }

        public Task<string> InitiateAsync(string storageUri, string mimeType, CancellationToken cancellationToken = default)
        {
            var uploadId = $"up-{Guid.NewGuid():N}";
            _uploads[uploadId] = [];
            return Task.FromResult(uploadId);
        }

        public Task<Uri> CreatePartUploadUriAsync(string storageUri, string uploadId, int partNumber, TimeSpan lifetime, CancellationToken cancellationToken = default)
            => Task.FromResult(new Uri($"https://storage.test.local/multipart/{uploadId}/{partNumber}"));

        public Task<MultipartUploadedPart> UploadPartAsync(string storageUri, string uploadId, int partNumber, Stream content, long sizeBytes, CancellationToken cancellationToken = default)
        {
            var part = new MultipartUploadedPart(partNumber, sizeBytes, Guid.NewGuid().ToString("N"));
            _uploads.GetOrAdd(uploadId, _ => []).Add(part);
            return Task.FromResult(part);
        }

        public Task<IReadOnlyList<MultipartUploadedPart>> ListPartsAsync(string storageUri, string uploadId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<MultipartUploadedPart>>(_uploads.GetValueOrDefault(uploadId, []));

        public Task CompleteAsync(string storageUri, string uploadId, IReadOnlyList<MultipartUploadedPart> parts, CancellationToken cancellationToken = default)
        {
            var totalBytes = parts.Sum(p => p.SizeBytes);
            SeedObject(storageUri, new byte[Math.Max(1, (int)Math.Min(totalBytes, 1024))], "application/octet-stream");
            return Task.CompletedTask;
        }

        public Task AbortAsync(string storageUri, string uploadId, CancellationToken cancellationToken = default)
        {
            _uploads.TryRemove(uploadId, out _);
            return Task.CompletedTask;
        }
    }

    public sealed class FakeApiMetashapeService : IMetashapeService
    {
        public bool FailMetashapeEngine { get; set; }
        public List<string> RequestedEngines { get; } = [];

        public Task<MetashapeTaskCreatedResult> CreateTaskAsync(
            Guid missionId, Guid tenantId, Guid farmId, IEnumerable<MetashapeTaskImageItem> images,
            MetashapeTaskOptions? options = null, CancellationToken cancellationToken = default)
            => CreateTaskAsync(missionId, tenantId, farmId, images, options, "metashape", null, cancellationToken);

        public Task<MetashapeTaskCreatedResult> CreateTaskAsync(
            Guid missionId, Guid tenantId, Guid farmId, IEnumerable<MetashapeTaskImageItem> images,
            MetashapeTaskOptions? options, string engine, IReadOnlyList<MissionTelemetryPointItem>? telemetryPoints = null,
            CancellationToken cancellationToken = default)
        {
            RequestedEngines.Add(engine);
            if (FailMetashapeEngine && string.Equals(engine, "metashape", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new MetashapeTaskCreatedResult(false, null, "Metashape engine unreachable (simulated failure)."));
            }

            return Task.FromResult(new MetashapeTaskCreatedResult(true, $"{engine}-task-{missionId:N}", null));
        }

        public Task<MetashapeTaskStatusResult> GetTaskStatusAsync(string taskId, CancellationToken cancellationToken = default)
            => Task.FromResult(new MetashapeTaskStatusResult(
                true,
                taskId,
                "COMPLETED",
                3,
                100,
                "Completed",
                1200,
                new MetashapeOutputMetadata(
                    $"minio://{TestBucket}/ortho/{taskId}.tif",
                    $"minio://{TestBucket}/ortho/{taskId}.jpg",
                    $"https://storage.test.local/{taskId}.tif",
                    $"https://storage.test.local/{taskId}.jpg",
                    new MapBounds(10.50, 10.52, 106.50, 106.52),
                    new MapCorners(
                        new MapCoordinate(10.52, 106.50),
                        new MapCoordinate(10.52, 106.52),
                        new MapCoordinate(10.50, 106.52),
                        new MapCoordinate(10.50, 106.50)),
                    4000, 3000, 1024000, 204800,
                    new string('a', 64), new string('b', 64)),
                null));

        public Task<bool> CancelTaskAsync(string taskId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<SliceTilesResult> SliceTilesAsync(
            Guid missionId, Guid tenantId, string? tifStorageKey = null, int tileSize = 640, int overlap = 64,
            bool dualScale = true, object? polygonGeoJson = null, bool uploadToMinio = false, Guid? tilingJobId = null,
            Guid? tilingRunId = null, string? sourceSha256 = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new SliceTilesResult(true, missionId, 1, 1, 0, dualScale, []));

        public Task<DetectMissionTreesResult> DetectMissionTreesAsync(
            Guid missionId, Guid tenantId, double confidenceThreshold = 0.25, double rowSpacing = 2.8, double colSpacing = 2.5,
            object? polygonGeoJson = null, double? anchorLat = null, double? anchorLon = null, double? customAngleDeg = null,
            string? tileManifestStorageKey = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new DetectMissionTreesResult(true, missionId, "yolo", 1, 0, 0, 0, 2.8, 2.5, 0, 0, null, [], []));

        public Task<DetectMissionDiseasesResult> DetectMissionDiseasesAsync(
            Guid missionId, Guid tenantId, IEnumerable<MetashapeTaskImageItem>? images = null, double confidenceThreshold = 0.25,
            object? polygonGeoJson = null, IReadOnlyList<MissionTelemetryPointItem>? telemetryPoints = null,
            bool preferTelemetryPosition = true,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DetectMissionDiseasesResult(
                true, missionId, "combo-v1", 0, 0, new Dictionary<string, int>(), null, []));

        public Task<DetectMissionTreesResult> RecalculateTreeGridAsync(
            Guid missionId, IReadOnlyList<TreeDetectionItem> activeTrees, double rowSpacing = 2.8, double colSpacing = 2.5,
            object? polygonGeoJson = null, double? anchorLat = null, double? anchorLon = null, double? customAngleDeg = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DetectMissionTreesResult(true, missionId, "grid", 0, 0, activeTrees.Count, 0, rowSpacing, colSpacing, 0, 0, null, activeTrees, []));

        public Task<(byte[] Bytes, string FileName)?> DownloadTreesCsvAsync(Guid missionId, CancellationToken cancellationToken = default)
            => Task.FromResult<(byte[] Bytes, string FileName)?>(null);

        public Task<(byte[] Bytes, string FileName)?> DownloadDiseasesCsvAsync(Guid missionId, CancellationToken cancellationToken = default)
            => Task.FromResult<(byte[] Bytes, string FileName)?>(null);

        public Task<DiseaseDetectionProgress?> GetDiseaseProgressAsync(Guid missionId, CancellationToken cancellationToken = default)
            => Task.FromResult<DiseaseDetectionProgress?>(null);
    }

    private sealed class FakeApiSePayGateway(string prefix) : ISurveyPaymentGateway
    {
        public string Provider => "sepay";
        public bool SupportsV3BalanceCheckout => true;

        public string GetBalanceCheckoutReference(Guid paymentId)
        {
            Span<byte> bytes = stackalloc byte[17];
            paymentId.TryWriteBytes(bytes[..16]);
            bytes[16] = 0;
            var value = new BigInteger(bytes);
            const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
            Span<char> buffer = stackalloc char[32];
            var idx = buffer.Length;
            while (value > 0)
            {
                value = BigInteger.DivRem(value, 36, out var rem);
                buffer[--idx] = alphabet[(int)rem];
            }
            return $"{prefix}{new string(buffer[idx..])}";
        }

        public Task<Result<PaymentSessionResult>> CreateSessionAsync(CreatePaymentSession request, CancellationToken cancellationToken = default)
        {
            var reference = request.BalanceCheckoutReference ?? GetBalanceCheckoutReference(request.PaymentId);
            return Task.FromResult(Result.Success(new PaymentSessionResult(
                reference,
                new Uri($"https://pay-sandbox.sepay.vn/v1/checkout/mock/{reference}"),
                reference,
                request.RequestedAt.AddMinutes(15))));
        }
    }
}
