using AgriDrone.Database.Surveys;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace AgriDrone.IntegrationTests;

public sealed class V3ManagerAssignmentAndDeadlineIntegrationTests()
    : V303H2IntegrationTestBase("mgr_deadline")
{
    [Fact]
    public async Task PolicyUniqueActiveIndexBlocksSecondNullEffectiveToRowInPostgres()
    {
        var seeded = await SeedV3OrderGraphAsync(DatabaseName);
        var now = DateTimeOffset.UtcNow;

        await using var db = CreateContext(DatabaseName);
        // SeedV3OrderGraphAsync already inserted version 1 with effective_to IS NULL.
        var duplicateActive = ManagerFlightDeadlinePolicy.Create(
            Guid.NewGuid(),
            versionNumber: 2,
            predecessorVersionId: null,
            defaultDeadlineDays: 5,
            minAllowedDeadlineDays: 1,
            maxAllowedDeadlineDays: 30,
            allowPerOrderOverride: true,
            timeZoneId: "Asia/Ho_Chi_Minh",
            effectiveFrom: now,
            effectiveTo: null,
            createdBy: seeded.AdminUserId,
            createdAt: now,
            reasonCode: "DUPLICATE_ACTIVE_TEST");

        db.Set<ManagerFlightDeadlinePolicy>().Add(duplicateActive);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var pg = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, pg.SqlState);
        Assert.Equal("uq_mgr_deadline_policies_one_active", pg.ConstraintName);
    }

    [Fact]
    public async Task OverdueCheckoutRejectsPriorApprovedExtensionAndSucceedsAfterOverrunExplanationWithDroneMissionXmin()
    {
        var t0 = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var start = t0.AddMonths(3);
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: SurveyOrderStatus.AwaitingInputReview,
            proposedCaptureStartAt: start);
        var clock = new TestClock(t0);
        var evidence = new InMemoryDeadlineEvidenceStorage();

        // Assign manager via V3OrderLifecycleActions to create an active assignment + policy + mark manager Busy
        var profileId = await GetManagerProfileIdAsync(DatabaseName, seeded.ManagerUserId);
        var initialVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);

        await using (var db = CreateContext(DatabaseName))
        {
            await EnsureSystemManagerRoleAsync(db, seeded.ManagerUserId);

            var lifecycle = new V3OrderLifecycleActions(db, new TestExecutionContext(seeded.AdminUserId), clock);
            var assignResult = await lifecycle.AssignManagerAsync(
                seeded.OrderId,
                initialVersion,
                Guid.NewGuid(),
                profileId,
                "Assign for integration test",
                flightDeadlineDays: 3,
                CancellationToken.None);
            Assert.True(assignResult.IsSuccess, assignResult.Error?.Description);

            // Seed a real DroneMission row for this order so CheckoutOrderAsync exercises SELECT dm.*, dm.xmin
            var emptyJson = "{}";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO mission.drone_missions
                    (id, survey_order_id, tenant_id, farm_id, drone_id, created_by, mission_code,
                     mission_purpose, preparation_operation_id, status, requires_baseline_completion,
                     flight_parameters, created_at, updated_at)
                VALUES
                    ({Guid.NewGuid()}, {seeded.OrderId}, {seeded.TenantId}, {seeded.FarmId}, {seeded.DroneId},
                     {seeded.ManagerUserId}, {"MSN-" + Guid.NewGuid().ToString("N")[..8]},
                     'CAPTURE'::system.mission_purpose, {Guid.NewGuid()}, 'COMPLETED'::system.mission_status,
                     FALSE, {emptyJson}::jsonb, {t0}, {t0});
                """);
        }

        // 1) Manager accepts the order
        await using (var db = CreateContext(DatabaseName))
        {
            var coordinator = new ManagerOrderAssignmentCoordinator(
                db, new TestExecutionContext(seeded.ManagerUserId), clock, evidence);
            var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
            var accept = await coordinator.AcceptOrderAsync(
                seeded.OrderId, orderVersion, Guid.NewGuid(), "Nhận đơn khảo sát", CancellationToken.None);
            Assert.True(accept.IsSuccess, accept.Error?.Description);
            Assert.Equal("Accepted", accept.Value.AssignmentStatus);
        }

        // 2) Submitting OverrunExplanation BEFORE deadline is rejected (MANAGER_ORDER_NOT_OVERDUE)
        var validRef = evidence.AddProof(seeded.TenantId, seeded.OrderId, "weather-proof.pdf");
        await using (var db = CreateContext(DatabaseName))
        {
            var overrunCoordinator = new ManagerFlightDeadlineOverrunCoordinator(
                db, new TestExecutionContext(seeded.ManagerUserId), clock, evidence);

            var assignment = await db.Set<SurveyOrderManagerAssignment>()
                .SingleAsync(a => a.SurveyOrderId == seeded.OrderId &&
                    a.Status == SurveyOrderManagerAssignmentStatus.Accepted);
            Assert.Equal(start, assignment.FlightDeadlineStartAt);
            Assert.Equal(ManagerFlightDeadlineCalculator.Calculate(start, 3).DeadlineAtUtc,
                assignment.CurrentFlightDeadlineAt);
            var earlyExtension = await overrunCoordinator.SubmitOverrunAsync(
                seeded.OrderId, ManagerDeadlineOverrunKind.ExtensionRequest,
                ManagerDeadlineOverrunReasonCodes.WeatherAdverse,
                "Early extension request before the scheduled season.",
                validRef, "Weather alert", 2, Guid.NewGuid(), CancellationToken.None);
            Assert.True(earlyExtension.IsFailure);
            Assert.Equal("MANAGER_FLIGHT_NOT_STARTED", earlyExtension.Error.Code);
            clock.UtcNow = start;

            var earlyExplanation = await overrunCoordinator.SubmitOverrunAsync(
                seeded.OrderId,
                ManagerDeadlineOverrunKind.OverrunExplanation,
                ManagerDeadlineOverrunReasonCodes.WeatherAdverse,
                "Attempting early overrun explanation before deadline passes.",
                validRef,
                "Early weather proof",
                requestedExtensionDays: null,
                Guid.NewGuid(),
                CancellationToken.None);
            Assert.True(earlyExplanation.IsFailure);
            Assert.Equal("MANAGER_ORDER_NOT_OVERDUE", earlyExplanation.Error.Code);

            // 3) Forged/non-existent MinIO reference is rejected with 422 MANAGER_DEADLINE_EVIDENCE_INVALID
            var fakeExtension = await overrunCoordinator.SubmitOverrunAsync(
                seeded.OrderId,
                ManagerDeadlineOverrunKind.ExtensionRequest,
                ManagerDeadlineOverrunReasonCodes.WeatherAdverse,
                "Requesting extension with forged MinIO path.",
                $"minio://agridrone/deadline-overrun-evidence/{seeded.TenantId:D}/{Guid.NewGuid():D}/fake.pdf",
                "Forged proof",
                requestedExtensionDays: 2,
                Guid.NewGuid(),
                CancellationToken.None);
            Assert.True(fakeExtension.IsFailure);
            Assert.Equal(ManagerFlightDeadlineErrors.EvidenceInvalidCode, fakeExtension.Error.Code);

            // 4) Valid ExtensionRequest is submitted and approved by Admin (+2 days)
            var extSubmit = await overrunCoordinator.SubmitOverrunAsync(
                seeded.OrderId,
                ManagerDeadlineOverrunKind.ExtensionRequest,
                ManagerDeadlineOverrunReasonCodes.WeatherAdverse,
                "Heavy storm across farm area prevented flight window.",
                validRef,
                "Meteorological alert PDF",
                requestedExtensionDays: 2,
                Guid.NewGuid(),
                CancellationToken.None);
            Assert.True(extSubmit.IsSuccess, extSubmit.Error?.Description);

            var adminOverrunCoordinator = new ManagerFlightDeadlineOverrunCoordinator(
                db, new TestExecutionContext(seeded.AdminUserId), clock, evidence);
            evidence.RemoveProof(validRef);
            var missingProof = await adminOverrunCoordinator.DecideOverrunAsync(
                seeded.OrderId, extSubmit.Value.Id, true, "Xác minh bằng chứng", 2, CancellationToken.None);
            Assert.True(missingProof.IsFailure);
            Assert.Equal(ManagerFlightDeadlineErrors.EvidenceInvalidCode, missingProof.Error.Code);
            evidence.AddProof(seeded.TenantId, seeded.OrderId, "weather-proof.pdf");
            var extApprove = await adminOverrunCoordinator.DecideOverrunAsync(
                seeded.OrderId,
                extSubmit.Value.Id,
                approved: true,
                reviewNote: "Đã xác minh cảnh báo thời tiết, duyệt gia hạn 2 ngày.",
                approvedExtensionDays: 2,
                CancellationToken.None);
            Assert.True(extApprove.IsSuccess, extApprove.Error?.Description);
            Assert.NotNull(extApprove.Value.NewFlightDeadlineAt);

            // Advance clock past the NEW extended deadline by 1 minute
            clock.UtcNow = extApprove.Value.NewFlightDeadlineAt!.Value.AddMinutes(1);
        }

        // 5) Overdue Checkout MUST STILL BE BLOCKED despite prior approved ExtensionRequest
        await using (var db = CreateContext(DatabaseName))
        {
            var coordinator = new ManagerOrderAssignmentCoordinator(
                db, new TestExecutionContext(seeded.ManagerUserId), clock, evidence);
            var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
            var blockedCheckout = await coordinator.CheckoutOrderAsync(
                seeded.OrderId, orderVersion, Guid.NewGuid(), "Try checkout without explanation", CancellationToken.None);
            Assert.True(blockedCheckout.IsFailure);
            Assert.Equal(ManagerFlightDeadlineErrors.OverrunEvidenceRequiredCode, blockedCheckout.Error.Code);

            var scheduleQueries = new SystemManagerScheduleQueries(
                db, new TestExecutionContext(seeded.AdminUserId), clock);
            var board = await scheduleQueries.GetManagerAvailabilityBoardAsync(
                new ManagerAvailabilityBoardFilter(HasOverdueDeadline: true),
                new PagedRequest(1, 20),
                CancellationToken.None);
            Assert.True(board.IsSuccess);
            var managerRow = Assert.Single(board.Value.Items, x => x.ManagerProfileId == profileId);
            Assert.False(managerRow.CanBeAssignedNewOrder);
            Assert.Equal("BUSY_WITH_OVERDUE_ORDER_PENDING_CHECKOUT", managerRow.AssignmentBlockReason);
            Assert.NotNull(managerRow.ActiveAssignment);
            Assert.False(managerRow.ActiveAssignment!.CanCheckout);
            Assert.Equal(ManagerFlightDeadlineErrors.OverrunEvidenceRequiredCode, managerRow.ActiveAssignment.CheckoutBlockReason);
        }

        // 6) Manager submits valid OverrunExplanation for the missed extended deadline -> Checkout succeeds and releases Busy -> Available
        var explanationRef = evidence.AddProof(seeded.TenantId, seeded.OrderId, "post-deadline-proof.png");
        await using (var db = CreateContext(DatabaseName))
        {
            var overrunCoordinator = new ManagerFlightDeadlineOverrunCoordinator(
                db, new TestExecutionContext(seeded.ManagerUserId), clock, evidence);
            var explanation = await overrunCoordinator.SubmitOverrunAsync(
                seeded.OrderId,
                ManagerDeadlineOverrunKind.OverrunExplanation,
                ManagerDeadlineOverrunReasonCodes.SiteAccessBlocked,
                "Road access to the dragon fruit farm was flooded until after deadline.",
                explanationRef,
                "Photo of flooded access road",
                requestedExtensionDays: null,
                Guid.NewGuid(),
                CancellationToken.None);
            Assert.True(explanation.IsSuccess, explanation.Error?.Description);

            var assignmentCoordinator = new ManagerOrderAssignmentCoordinator(
                db, new TestExecutionContext(seeded.ManagerUserId), clock, evidence);
            var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
            var checkout = await assignmentCoordinator.CheckoutOrderAsync(
                seeded.OrderId, orderVersion, Guid.NewGuid(), "Hoàn tất bay và chốt ảnh đầu vào", CancellationToken.None);
            Assert.True(checkout.IsSuccess, checkout.Error?.Description);
            Assert.Equal("CheckedOut", checkout.Value.AssignmentStatus);
            Assert.Equal("Available", checkout.Value.ManagerAvailability);
        }
    }

    [Fact]
    public async Task CancelOrderReleasesAssignmentWithoutFlippingUnavailableManagerBackToAvailable()
    {
        var seeded = await SeedV3OrderGraphAsync(
            DatabaseName,
            initialStatus: SurveyOrderStatus.AwaitingAppointment,
            hasConfirmedAppointment: false);

        var clock = new TestClock(new DateTimeOffset(2026, 12, 9, 4, 0, 0, TimeSpan.Zero));
        var profileId = await GetManagerProfileIdAsync(DatabaseName, seeded.ManagerUserId);
        var orderVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);

        await using (var db = CreateContext(DatabaseName))
        {
            await EnsureSystemManagerRoleAsync(db, seeded.ManagerUserId);

            var lifecycle = new V3OrderLifecycleActions(db, new TestExecutionContext(seeded.AdminUserId), clock);
            var assign = await lifecycle.AssignManagerAsync(
                seeded.OrderId, orderVersion, Guid.NewGuid(), profileId, "Assign before cancel", 7, CancellationToken.None);
            Assert.True(assign.IsSuccess, assign.Error?.Description);

            // Simulate Admin marking the Manager Unavailable while order is still open
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE identity.system_manager_profiles
                SET availability = 'UNAVAILABLE'::system.system_manager_availability_status
                WHERE id = {profileId};
                """);
        }

        var latestVersion = await GetOrderVersionAsync(DatabaseName, seeded.OrderId);
        await using (var db = CreateContext(DatabaseName))
        {
            var coordinator = CreateCoordinator(db, timeProvider: clock);
            var cancel = await coordinator.CancelOrderAsync(
                CreateOwnerCancellation(seeded, latestVersion),
                CancellationToken.None);
            Assert.True(cancel.Success, cancel.ErrorMessage);
        }

        await using (var verify = CreateContext(DatabaseName))
        {
            var profile = await verify.Set<SystemManagerProfile>()
                .AsNoTracking()
                .SingleAsync(p => p.Id == profileId);
            var assignment = await verify.Set<SurveyOrderManagerAssignment>()
                .AsNoTracking()
                .SingleAsync(a => a.SurveyOrderId == seeded.OrderId);

            Assert.Equal(SurveyOrderManagerAssignmentStatus.Cancelled, assignment.Status);
            Assert.Equal(SystemManagerAvailabilityStatus.Unavailable, profile.Availability);
        }
    }

    private static Task<int> EnsureSystemManagerRoleAsync(
        AgriDrone.Database.AgriDroneSchemaDbContext db,
        Guid managerUserId) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO identity.roles (id, code, name)
            VALUES ({Guid.NewGuid()}, 'SYSTEM_MANAGER', 'System Manager')
            ON CONFLICT (code) DO NOTHING;

            INSERT INTO identity.user_roles (user_id, role_id)
            SELECT {managerUserId}, role.id
            FROM identity.roles role
            WHERE role.code = 'SYSTEM_MANAGER'
            ON CONFLICT DO NOTHING;
            """);

    private static async Task<Guid> GetManagerProfileIdAsync(string databaseName, Guid managerUserId)
    {
        await using var db = CreateContext(databaseName);
        return await db.Set<SystemManagerProfile>()
            .AsNoTracking()
            .Where(p => p.UserId == managerUserId)
            .Select(p => p.Id)
            .SingleAsync();
    }

    private sealed class InMemoryDeadlineEvidenceStorage : IManagerDeadlineEvidenceStorage
    {
        private readonly HashSet<string> _references = new(StringComparer.Ordinal);

        public void RemoveProof(string reference) => _references.Remove(reference);

        public string AddProof(Guid tenantId, Guid orderId, string fileName)
        {
            var reference = $"minio://agridrone/deadline-overrun-evidence/{tenantId:D}/{orderId:D}/{fileName}";
            _references.Add(reference);
            return reference;
        }

        public Task<DeadlineEvidenceUploadResult> UploadAsync(
            Guid tenantId,
            Guid orderId,
            Stream content,
            CancellationToken cancellationToken = default)
        {
            var reference = AddProof(tenantId, orderId, $"{Guid.NewGuid():N}.pdf");
            return Task.FromResult(new DeadlineEvidenceUploadResult(reference, "application/pdf", 128));
        }

        public Task<bool> ExistsAsync(
            Guid tenantId,
            Guid orderId,
            string reference,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                reference.StartsWith($"minio://agridrone/deadline-overrun-evidence/{tenantId:D}/{orderId:D}/", StringComparison.Ordinal) &&
                _references.Contains(reference));

        public Task<Uri> GetDownloadUriAsync(string reference, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Uri($"https://media.test.local/{Uri.EscapeDataString(reference)}"));
    }
}
