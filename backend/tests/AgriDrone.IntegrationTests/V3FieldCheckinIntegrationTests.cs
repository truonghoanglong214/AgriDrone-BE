using System.Security.Cryptography;
using System.Text.Json;
using AgriDrone.Database;
using AgriDrone.Database.Surveys;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.Modules.Surveys.Application.Abstractions.Orders;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V3FieldCheckinIntegrationTests()
    : V303H2IntegrationTestBase("field_checkin")
{
    private static readonly byte[] ValidJpegBytes =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    [Fact]
    public async Task FailClosedWithoutPolicyAndStartFlightBlockedWhenRequired()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var storage = new InMemoryFieldEvidenceStorage();

        var (attemptId, attemptVersion, missionId) = await PrepareAttemptWithPreflightAsync(seeded, clock);

        await using (var db = CreateContext(DatabaseName))
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM survey.field_checkin_policies;");

            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var challengeResult = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(challengeResult.IsFailure);
            Assert.Equal(FieldCheckinErrors.PolicyNotConfiguredCode, challengeResult.Error.Code);

            var execution = CreateCoordinator(db, timeProvider: clock);
            var startNoPolicy = await execution.StartFlightAsync(CreateStartFlightRequest(
                seeded,
                await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                attemptId,
                attemptVersion,
                missionId));
            Assert.False(startNoPolicy.Success);
            Assert.Equal(FieldCheckinErrors.PolicyNotConfiguredCode, startNoPolicy.ErrorCode);
        }

        await SeedActiveFieldCheckinPolicyAsync(
            seeded.AdminUserId,
            clock.GetUtcNow(),
            requireForStartFlight: true,
            enforceCapturedAfterChallenge: true,
            outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
            maxEvidences: 3);

        await using (var db = CreateContext(DatabaseName))
        {
            var execution = CreateCoordinator(db, timeProvider: clock);
            var startBlocked = await execution.StartFlightAsync(CreateStartFlightRequest(
                seeded,
                await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                attemptId,
                attemptVersion,
                missionId));
            Assert.False(startBlocked.Success);
            Assert.Equal(FieldCheckinErrors.FieldCheckinRequiredCode, startBlocked.ErrorCode);
        }
    }

    [Fact]
    public async Task ChallengeReuseAndEnforceCapturedAfterChallengeToggleWorkWithVersionedPolicy()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var storage = new InMemoryFieldEvidenceStorage();

        await SetFarmApprovedBoundaryAsync(seeded.TenantId, seeded.FarmId, seeded.RequestId, seeded.ManagerUserId, seeded.OwnerUserId, clock.GetUtcNow());
        var (attemptId, _, _) = await PrepareAttemptWithPreflightAsync(seeded, clock);

        var v1Id = await SeedActiveFieldCheckinPolicyAsync(
            seeded.AdminUserId,
            clock.GetUtcNow(),
            requireForStartFlight: true,
            enforceCapturedAfterChallenge: true,
            outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
            maxEvidences: 3);

        FieldCheckinChallengeView firstChallenge;
        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var res1 = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(res1.IsSuccess, res1.Error?.Description);
            Assert.False(res1.Value.Reused);
            firstChallenge = res1.Value;

            clock.UtcNow = clock.UtcNow.AddSeconds(10);
            var res2 = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(res2.IsSuccess, res2.Error?.Description);
            Assert.True(res2.Value.Reused);
            Assert.Equal(firstChallenge.ChallengeId, res2.Value.ChallengeId);
            Assert.Equal(firstChallenge.Nonce, res2.Value.Nonce);

            var preChallengePhoto = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                firstChallenge.Nonce,
                Guid.NewGuid(),
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: firstChallenge.IssuedAt.AddSeconds(-90)));

            Assert.True(preChallengePhoto.IsFailure);
            Assert.Equal(FieldCheckinErrors.CapturedBeforeChallengeCode, preChallengePhoto.Error.Code);
        }

        // Publish v2 policy disabling EnforceCapturedAfterChallenge
        await using (var db = CreateContext(DatabaseName))
        {
            var closeAt = clock.GetUtcNow();
            var v1 = await db.Set<FieldCheckinPolicy>().SingleAsync(p => p.Id == v1Id);
            v1.Close(closeAt);
            var v2 = FieldCheckinPolicy.Create(
                Guid.CreateVersion7(),
                versionNumber: 2,
                predecessorVersionId: v1.Id,
                requireForStartFlight: true,
                challengeTtlSeconds: 300,
                challengeReuseMinRemainingSeconds: 60,
                enforceCapturedAfterChallenge: false,
                maxCaptureAgeSeconds: 300,
                maxFutureSkewSeconds: 60,
                maxGpsAccuracyMeters: 150,
                farmBufferMeters: 300,
                outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
                maxEvidencesPerStagePerAttempt: 3,
                maxFileSizeBytes: 5_242_880,
                effectiveFrom: closeAt,
                effectiveTo: null,
                createdBy: seeded.AdminUserId,
                createdAt: closeAt,
                reasonCode: "RELAX_PRE_CHALLENGE_RULE");
            db.Set<FieldCheckinPolicy>().Add(v2);
            await db.SaveChangesAsync();

            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var v2Challenge = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(v2Challenge.IsSuccess, v2Challenge.Error?.Description);
            Assert.Equal(2, v2Challenge.Value.PolicyVersionNumber);

            var submit = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                v2Challenge.Value.Nonce,
                Guid.NewGuid(),
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: v2Challenge.Value.IssuedAt.AddSeconds(-90)));

            Assert.True(submit.IsSuccess, submit.Error?.Description);
            Assert.Equal(CaptureFieldEvidenceVerificationStatus.Verified, submit.Value.VerificationStatus);
        }
    }

    [Fact]
    public async Task FarmLocationFallbackHierarchyAndOutOfRangeModesBehaveCorrectly()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var storage = new InMemoryFieldEvidenceStorage();

        var (attemptId, _, _) = await PrepareAttemptWithPreflightAsync(seeded, clock);
        var v1Id = await SeedActiveFieldCheckinPolicyAsync(
            seeded.AdminUserId,
            clock.GetUtcNow(),
            requireForStartFlight: true,
            enforceCapturedAfterChallenge: true,
            outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
            maxEvidences: 5);

        // 1) Farm has NO boundary and NO center_point -> 409 FARM_LOCATION_NOT_CONFIGURED
        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var noLoc = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(noLoc.IsFailure);
            Assert.Equal(FieldCheckinErrors.FarmLocationNotConfiguredCode, noLoc.Error.Code);
        }

        // 2) Set center_point + area_hectares = 1.0 -> FARM_CENTER_AREA; far point rejected in STRICT_REJECT
        await using (var db = CreateContext(DatabaseName))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE farm.farms
                SET center_point = ST_SetSRID(ST_MakePoint(106.5, 10.5), 4326),
                    area_hectares = 1.0000
                WHERE id = {seeded.FarmId};
                """);

            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var ch = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(ch.IsSuccess, ch.Error?.Description);
            Assert.Equal("FARM_CENTER_AREA", ch.Value.DistanceReferenceSource);

            var farStrict = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                Guid.NewGuid(),
                latitude: 10.51,
                longitude: 106.51,
                deviceCapturedAt: clock.GetUtcNow()));
            Assert.True(farStrict.IsFailure);
            Assert.Equal(FieldCheckinErrors.OutOfRangeCode, farStrict.Error.Code);
            Assert.Equal(0, storage.UploadCount);

            // Switch to FLAG_FOR_REVIEW -> far point saved as FlaggedOutOfRange
            var v1 = await db.Set<FieldCheckinPolicy>().SingleAsync(p => p.Id == v1Id);
            var closeAt = clock.GetUtcNow();
            v1.Close(closeAt);
            db.Set<FieldCheckinPolicy>().Add(FieldCheckinPolicy.Create(
                Guid.CreateVersion7(), 2, v1.Id, true, 300, 60, true, 300, 60, 150, 300,
                FieldCheckinOutOfRangeMode.FlagForReview, 5, 5_242_880,
                closeAt, null, seeded.AdminUserId, closeAt, "FLAG_OUT_OF_RANGE"));
            await db.SaveChangesAsync();

            var ch2 = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(ch2.IsSuccess, ch2.Error?.Description);
            var flagged = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch2.Value.Nonce,
                Guid.NewGuid(),
                latitude: 10.51,
                longitude: 106.51,
                deviceCapturedAt: clock.GetUtcNow()));
            Assert.True(flagged.IsSuccess, flagged.Error?.Description);
            Assert.Equal(CaptureFieldEvidenceVerificationStatus.FlaggedOutOfRange, flagged.Value.VerificationStatus);
        }

        // 3) Set farms.boundary -> FARM_POLYGON, then approved boundary -> APPROVED_BOUNDARY
        await using (var db = CreateContext(DatabaseName))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE farm.farms
                SET boundary = ST_GeomFromText('POLYGON((106.49 10.49, 106.51 10.49, 106.51 10.51, 106.49 10.51, 106.49 10.49))', 4326)
                WHERE id = {seeded.FarmId};
                """);

            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var chPoly = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(chPoly.IsSuccess, chPoly.Error?.Description);
            Assert.Equal("FARM_POLYGON", chPoly.Value.DistanceReferenceSource);

            await SetFarmApprovedBoundaryAsync(seeded.TenantId, seeded.FarmId, seeded.RequestId, seeded.ManagerUserId, seeded.OwnerUserId, clock.GetUtcNow());
            var chApproved = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(chApproved.IsSuccess, chApproved.Error?.Description);
            Assert.Equal("APPROVED_BOUNDARY", chApproved.Value.DistanceReferenceSource);
        }
    }

    [Fact]
    public async Task IdempotencyConflictConcurrentRaceCleanupLimitAndUnsupportedStage()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var storage = new InMemoryFieldEvidenceStorage();

        await SetFarmApprovedBoundaryAsync(seeded.TenantId, seeded.FarmId, seeded.RequestId, seeded.ManagerUserId, seeded.OwnerUserId, clock.GetUtcNow());
        var (attemptId, _, _) = await PrepareAttemptWithPreflightAsync(seeded, clock);
        await SeedActiveFieldCheckinPolicyAsync(
            seeded.AdminUserId,
            clock.GetUtcNow(),
            requireForStartFlight: true,
            enforceCapturedAfterChallenge: true,
            outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
            maxEvidences: 2);

        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var ch = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(ch.IsSuccess, ch.Error?.Description);

            // Unsupported stage in MVP
            var badStage = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                Guid.NewGuid(),
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: clock.GetUtcNow(),
                stage: "POST_FLIGHT"));
            Assert.True(badStage.IsFailure);
            Assert.Equal(FieldCheckinErrors.StageUnsupportedCode, badStage.Error.Code);

            // Valid submit + idempotent replay + conflict
            var op1 = Guid.NewGuid();
            var submit1 = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                op1,
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: clock.GetUtcNow()));
            Assert.True(submit1.IsSuccess, submit1.Error?.Description);
            Assert.False(submit1.Value.IsReplay);
            Assert.Equal(1, storage.UploadCount);

            var replay = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                op1,
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: clock.GetUtcNow()));
            Assert.True(replay.IsSuccess, replay.Error?.Description);
            Assert.True(replay.Value.IsReplay);
            Assert.Equal(1, storage.UploadCount);

            var conflict = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                op1,
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: clock.GetUtcNow(),
                overrideSha256: new string('f', 64)));
            Assert.True(conflict.IsFailure);
            Assert.Equal(FieldCheckinErrors.OperationConflictCode, conflict.Error.Code);
        }

        // Concurrent race sharing 1 nonce -> 1 succeeds, 1 cleans up uploaded MinIO object
        string raceNonce;
        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var chRace = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(chRace.IsSuccess, chRace.Error?.Description);
            raceNonce = chRace.Value.Nonce;
        }

        var t1 = Task.Run(async () =>
        {
            await using var db1 = CreateContext(DatabaseName);
            var checkin1 = CreateFieldCheckinCoordinator(db1, seeded.ManagerUserId, clock, storage);
            return await checkin1.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId, attemptId, raceNonce, Guid.NewGuid(), 10.5, 106.5, clock.GetUtcNow()));
        });
        var t2 = Task.Run(async () =>
        {
            await using var db2 = CreateContext(DatabaseName);
            var checkin2 = CreateFieldCheckinCoordinator(db2, seeded.ManagerUserId, clock, storage);
            return await checkin2.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId, attemptId, raceNonce, Guid.NewGuid(), 10.5, 106.5, clock.GetUtcNow()));
        });

        var raceResults = await Task.WhenAll(t1, t2);
        Assert.Equal(1, raceResults.Count(r => r.IsSuccess));
        Assert.Equal(1, raceResults.Count(r => r.IsFailure));
        Assert.NotEmpty(storage.DeletedKeys);

        // 3rd evidence hits MaxEvidencesPerStagePerAttempt = 2
        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var ch3 = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(ch3.IsSuccess, ch3.Error?.Description);

            var limitHit = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId, attemptId, ch3.Value.Nonce, Guid.NewGuid(), 10.5, 106.5, clock.GetUtcNow()));
            Assert.True(limitHit.IsFailure);
            Assert.Equal(FieldCheckinErrors.LimitReachedCode, limitHit.Error.Code);
        }
    }

    [Fact]
    public async Task StartFlightSucceedsAfterValidFieldCheckin()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var storage = new InMemoryFieldEvidenceStorage();

        await SetFarmApprovedBoundaryAsync(seeded.TenantId, seeded.FarmId, seeded.RequestId, seeded.ManagerUserId, seeded.OwnerUserId, clock.GetUtcNow());
        var (attemptId, attemptVersion, missionId) = await PrepareAttemptWithPreflightAsync(seeded, clock);
        await SeedActiveFieldCheckinPolicyAsync(
            seeded.AdminUserId,
            clock.GetUtcNow(),
            requireForStartFlight: true,
            enforceCapturedAfterChallenge: true,
            outOfRangeMode: FieldCheckinOutOfRangeMode.StrictReject,
            maxEvidences: 3);

        await using (var db = CreateContext(DatabaseName))
        {
            var checkin = CreateFieldCheckinCoordinator(db, seeded.ManagerUserId, clock, storage);
            var ch = await checkin.IssueChallengeAsync(seeded.OrderId, attemptId);
            Assert.True(ch.IsSuccess, ch.Error?.Description);

            var submit = await checkin.SubmitFieldCheckinAsync(CreateSubmitInput(
                seeded.OrderId,
                attemptId,
                ch.Value.Nonce,
                Guid.NewGuid(),
                latitude: 10.5,
                longitude: 106.5,
                deviceCapturedAt: clock.GetUtcNow()));
            Assert.True(submit.IsSuccess, submit.Error?.Description);
        }

        await using (var db = CreateContext(DatabaseName))
        {
            var execution = CreateCoordinator(db, timeProvider: clock);
            var startResult = await execution.StartFlightAsync(CreateStartFlightRequest(
                seeded,
                await GetOrderVersionAsync(DatabaseName, seeded.OrderId),
                attemptId,
                attemptVersion,
                missionId));
            Assert.True(startResult.Success, startResult.ErrorMessage);
            Assert.Equal("InFlight", startResult.Status);
        }
    }

    private async Task<(Guid AttemptId, uint AttemptVersion, Guid MissionId)> PrepareAttemptWithPreflightAsync(
        V3OrderTestGraph seeded,
        TimeProvider clock)
    {
        await using var db = CreateContext(DatabaseName);
        var execution = CreateCoordinator(db, timeProvider: clock);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        var prep = await execution.PrepareAttemptAsync(new PrepareCaptureAttemptRequest(
            seeded.OrderId,
            orderVersion,
            seeded.ManagerUserId,
            seeded.DroneId,
            "prep-field-checkin",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "prep-fp"));
        Assert.True(prep.Success, prep.ErrorMessage);

        var mission = await db.Set<DroneMission>().SingleAsync(m => m.Id == prep.MissionId);
        mission.CompletePreflight(
            Guid.NewGuid(),
            "1.0",
            JsonDocument.Parse("""{"battery":"ok"}"""),
            true,
            "Preflight passed",
            seeded.ManagerUserId,
            clock.GetUtcNow());
        await db.SaveChangesAsync();

        return (prep.AttemptId, prep.Version, prep.MissionId);
    }

    private async Task<Guid> SeedActiveFieldCheckinPolicyAsync(
        Guid adminUserId,
        DateTimeOffset now,
        bool requireForStartFlight,
        bool enforceCapturedAfterChallenge,
        FieldCheckinOutOfRangeMode outOfRangeMode,
        int maxEvidences)
    {
        await using var db = CreateContext(DatabaseName);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM survey.field_checkin_policies;");
        var policy = FieldCheckinPolicy.Create(
            Guid.CreateVersion7(),
            versionNumber: 1,
            predecessorVersionId: null,
            requireForStartFlight: requireForStartFlight,
            challengeTtlSeconds: 300,
            challengeReuseMinRemainingSeconds: 60,
            enforceCapturedAfterChallenge: enforceCapturedAfterChallenge,
            maxCaptureAgeSeconds: 300,
            maxFutureSkewSeconds: 60,
            maxGpsAccuracyMeters: 150,
            farmBufferMeters: 300,
            outOfRangeMode: outOfRangeMode,
            maxEvidencesPerStagePerAttempt: maxEvidences,
            maxFileSizeBytes: 5_242_880,
            effectiveFrom: now.AddMinutes(-1),
            effectiveTo: null,
            createdBy: adminUserId,
            createdAt: now.AddMinutes(-1),
            reasonCode: "TEST_FIELD_CHECKIN_POLICY");
        db.Set<FieldCheckinPolicy>().Add(policy);
        await db.SaveChangesAsync();
        return policy.Id;
    }

    private async Task SetFarmApprovedBoundaryAsync(
        Guid tenantId,
        Guid farmId,
        Guid requestId,
        Guid managerUserId,
        Guid ownerUserId,
        DateTimeOffset now)
    {
        await using var db = CreateContext(DatabaseName);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO farm.farm_boundaries
              (id, tenant_id, farm_id, version_number, geometry, source, source_survey_request_id,
               submitted_by, status, reviewed_by, reviewed_at, review_reason, created_at, updated_at)
            VALUES
              ({Guid.CreateVersion7()}, {tenantId}, {farmId}, 1,
               ST_GeomFromText('POLYGON((106.49 10.49, 106.51 10.49, 106.51 10.51, 106.49 10.51, 106.49 10.49))', 4326),
               'SYSTEM_MANAGER'::system.farm_boundary_source, {requestId},
               {managerUserId}, 'APPROVED'::system.farm_boundary_status,
               {ownerUserId}, {now}, 'Approved boundary for field check-in test',
               {now}, {now})
            ON CONFLICT DO NOTHING;
            """);
    }

    private static CaptureFieldCheckinCoordinator CreateFieldCheckinCoordinator(
        AgriDroneSchemaDbContext db,
        Guid actorId,
        TimeProvider clock,
        ICaptureFieldEvidenceStorage storage) =>
        new(db, new TestExecutionContext(actorId), clock, storage);

    private static SubmitFieldCheckinInput CreateSubmitInput(
        Guid orderId,
        Guid attemptId,
        string nonce,
        Guid operationId,
        double latitude,
        double longitude,
        DateTimeOffset deviceCapturedAt,
        string? stage = null,
        string? overrideSha256 = null) =>
        new(
            orderId,
            attemptId,
            new MemoryStream(ValidJpegBytes),
            nonce,
            operationId,
            overrideSha256 ?? Convert.ToHexStringLower(SHA256.HashData(ValidJpegBytes)),
            latitude,
            longitude,
            8.5,
            false,
            deviceCapturedAt,
            "ANDROID",
            "Pixel 8",
            stage,
            "Field check-in test");

    private static StartCaptureFlightRequest CreateStartFlightRequest(
        V3OrderTestGraph seeded,
        uint orderVersion,
        Guid attemptId,
        uint attemptVersion,
        Guid missionId) =>
        new(
            seeded.OrderId,
            orderVersion,
            attemptId,
            attemptVersion,
            missionId,
            seeded.ManagerUserId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "start-flight-fp");

    private sealed class InMemoryFieldEvidenceStorage : ICaptureFieldEvidenceStorage
    {
        private readonly Lock _gate = new();
        private readonly HashSet<string> _objects = new(StringComparer.Ordinal);

        public int UploadCount { get; private set; }
        public List<string> DeletedKeys { get; } = [];

        public Task<Result<CaptureFieldEvidenceUploadResult>> UploadAsync(
            Guid tenantId,
            Guid orderId,
            Guid attemptId,
            Stream content,
            string expectedSha256,
            int maxFileSizeBytes,
            CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            var bytes = ms.ToArray();
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(sha, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
            {
                return Task.FromResult(Result.Failure<CaptureFieldEvidenceUploadResult>(
                    FieldCheckinErrors.HashMismatch()));
            }

            var key = $"minio://agridrone-test/capture-field-evidence/{tenantId:D}/{orderId:D}/{attemptId:D}/{Guid.NewGuid():N}.jpg";
            lock (_gate)
            {
                UploadCount++;
                _objects.Add(key);
            }

            return Task.FromResult(Result.Success(
                new CaptureFieldEvidenceUploadResult(key, "image/jpeg", bytes.LongLength, sha)));
        }

        public Task<bool> ExistsAsync(
            Guid tenantId,
            Guid orderId,
            Guid attemptId,
            string reference,
            int maxFileSizeBytes,
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                return Task.FromResult(_objects.Contains(reference));
            }
        }

        public Task DeleteBestEffortAsync(string reference, CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                _objects.Remove(reference);
                DeletedKeys.Add(reference);
            }

            return Task.CompletedTask;
        }

        public Task<Uri> GetDownloadUriAsync(string reference, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Uri($"https://minio.test.local/{Uri.EscapeDataString(reference)}"));
    }
}
