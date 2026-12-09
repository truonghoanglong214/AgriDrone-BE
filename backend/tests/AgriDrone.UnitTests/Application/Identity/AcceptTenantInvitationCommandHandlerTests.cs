using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.Modules.Identity.Application.Abstractions.Messaging;
using AgriDrone.Modules.Identity.Application.Abstractions.Persistence;
using AgriDrone.Modules.Identity.Application.Abstractions.Services;
using AgriDrone.Modules.Identity.Application.Contracts.Invitations;
using AgriDrone.Modules.Identity.Application.Features.AcceptTenantInvitation;
using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Application.Identity;

public sealed class AcceptTenantInvitationCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleCreatesNewOwnerAccountUsingPresetFullNameAndPhoneWhenOnlyPasswordSupplied()
    {
        var fixture = CreateFixture(presetFullName: "Nguyen Van A", presetPhone: "+84 901-234-567");

        var result = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                "Password123!",
                FullName: null,
                Phone: null),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.AccountCreated);
        Assert.NotNull(fixture.Users.Added);
        Assert.Equal("Nguyen Van A", fixture.Users.Added!.FullName);
        Assert.Equal("0901234567", fixture.Users.Added.Phone);
        Assert.True(fixture.Memberships.AddCalled);
        Assert.Equal(1, fixture.Outbox.MessagesCount);
    }

    [Fact]
    public async Task HandleRejectsNewOwnerAccountWithoutPhoneWhenManualInvitationHasNoPresetPhone()
    {
        var fixture = CreateFixture(presetFullName: null, presetPhone: null);

        var result = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                "Password123!",
                FullName: "Nguyen Van B",
                Phone: null),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("TenantInvitation.PhoneNumberRequired", result.Error.Code);
        Assert.Null(fixture.Users.Added);
    }

    [Fact]
    public async Task HandleRejectsInvalidVietnamesePhoneWhenCreatingNewOwnerAccount()
    {
        var fixture = CreateFixture(presetFullName: null, presetPhone: null);

        var result = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                "Password123!",
                FullName: "Nguyen Van B",
                Phone: "090123"),
            CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("TenantInvitation.InvalidPhoneNumber", result.Error.Code);
        Assert.Null(fixture.Users.Added);
    }

    [Fact]
    public async Task HandlePopulatesMissingPhoneOnExistingUserFromPresetPhone()
    {
        var fixture = CreateFixture(presetFullName: "Nguyen Van C", presetPhone: "0908887776");
        var existingUser = User.Create(
            fixture.Invitation.Email,
            "existing-hash",
            "Existing Owner",
            phone: null,
            UserStatus.Active,
            Now.AddDays(-5));
        fixture.Users.Existing = existingUser;

        var result = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                Password: null,
                FullName: null,
                Phone: null),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.AccountCreated);
        Assert.Equal("0908887776", existingUser.Phone);
        Assert.True(fixture.Users.UpdatedCalled);
    }

    [Fact]
    public async Task HandleOverridesPresetFullNameAndPhoneWhenNewCustomerSuppliesExplicitValues()
    {
        var fixture = CreateFixture(presetFullName: "Nguyen Van A", presetPhone: "0901111111");

        var result = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                "Password123!",
                FullName: "  Tran Thi B  ",
                Phone: "+84 912-345-678"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.AccountCreated);
        Assert.NotNull(fixture.Users.Added);
        Assert.Equal("Tran Thi B", fixture.Users.Added!.FullName);
        Assert.Equal("0912345678", fixture.Users.Added.Phone);
    }

    [Fact]
    public async Task HandleRequiresPhoneForExistingUserMissingPhoneWhenInvitationHasNoPresetPhone()
    {
        var fixture = CreateFixture(presetFullName: null, presetPhone: null);
        var existingUser = User.Create(
            fixture.Invitation.Email,
            "existing-hash",
            "Existing Owner",
            phone: null,
            UserStatus.Active,
            Now.AddDays(-5));
        fixture.Users.Existing = existingUser;

        var missingResult = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                Password: null,
                FullName: null,
                Phone: null),
            CancellationToken.None);

        Assert.True(missingResult.IsFailure);
        Assert.Equal("TenantInvitation.PhoneNumberRequired", missingResult.Error.Code);
        Assert.False(fixture.Users.UpdatedCalled);

        var suppliedResult = await fixture.Handler.Handle(
            new AcceptTenantInvitationCommand(
                StubTokenService.PlainTextToken,
                Password: null,
                FullName: null,
                Phone: "+84 909-123-456"),
            CancellationToken.None);

        Assert.True(suppliedResult.IsSuccess);
        Assert.Equal("0909123456", existingUser.Phone);
        Assert.True(fixture.Users.UpdatedCalled);
    }

    private static Fixture CreateFixture(string? presetFullName, string? presetPhone)
    {
        var tenant = Tenant.Create("TEN-TEST01", "Test Farm Corp", GeneralStatus.Active, Now.AddDays(-2));
        var invitation = TenantInvitation.Create(
            tenant.Id,
            "owner@example.com",
            TenantMemberRole.Owner,
            TenantInvitationPurpose.OwnerProvisioning,
            StubTokenService.TokenHash,
            Guid.NewGuid(),
            Now.AddHours(24),
            Now.AddMinutes(-10),
            presetFullName,
            presetPhone);
        var users = new StubUserRepository();
        var memberships = new StubMembershipRepository();
        var outbox = new StubOutbox();
        var handler = new AcceptTenantInvitationCommandHandler(
            new StubTokenService(),
            new StubInvitationRepository(invitation),
            new StubTenantRepository(tenant),
            users,
            memberships,
            new StubPasswordService(),
            outbox,
            new StubExecutionContext(),
            new FixedTimeProvider(Now),
            new StubUnitOfWork());

        return new Fixture(handler, invitation, users, memberships, outbox);
    }

    private sealed record Fixture(
        AcceptTenantInvitationCommandHandler Handler,
        TenantInvitation Invitation,
        StubUserRepository Users,
        StubMembershipRepository Memberships,
        StubOutbox Outbox);

    private sealed class StubTokenService : IInvitationTokenService
    {
        public const string PlainTextToken = "plain-token";
        public const string TokenHash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
        public InvitationTokenResult Generate() => new(PlainTextToken, TokenHash);
        public string Hash(string plainTextToken) => TokenHash;
    }

    private sealed class StubInvitationRepository(TenantInvitation invitation) : ITenantInvitationRepository
    {
        public Task<TenantInvitation?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantInvitation?>(invitation);
        public Task<TenantInvitation?> GetByIdAsync(Guid invitationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantInvitation?>(invitationId == invitation.Id ? invitation : null);
        public Task<TenantInvitation?> GetPendingAsync(Guid tenantId, string email, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantInvitation?>(null);
        public Task<TenantInvitation?> GetPendingOwnerProvisioningAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantInvitation?>(null);
        public void Add(TenantInvitation value) { }
    }

    private sealed class StubTenantRepository(Tenant tenant) : ITenantRepository
    {
        public Task<Tenant?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Tenant?>(id == tenant.Id ? tenant : null);
        public Task<Tenant?> GetByIdIgnoreStatusAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Tenant?>(id == tenant.Id ? tenant : null);
        public Task<Tenant?> GetByCodeAsync(string tenantCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<Tenant?>(null);
        public void Add(Tenant value) { }
        public void Detach(Tenant value) { }
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public User? Existing { get; set; }
        public User? Added { get; private set; }
        public bool UpdatedCalled { get; private set; }

        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Existing?.Id == id ? Existing : Added?.Id == id ? Added : null);
        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
            Task.FromResult(Existing is not null && Existing.Email == email ? Existing : Added?.Email == email ? Added : null);
        public Task<User?> GetByEmailIncludingDeletedAsync(string email, CancellationToken cancellationToken = default) =>
            GetByEmailAsync(email, cancellationToken);
        public Task<IReadOnlyCollection<string>> GetSystemRoleCodesAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<string>>([]);
        public Task<List<User>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<User>());
        public void Add(User user) => Added = user;
        public void Update(User user) => UpdatedCalled = true;
    }

    private sealed class StubMembershipRepository : ITenantMembershipRepository
    {
        public bool AddCalled { get; private set; }
        public void Add(TenantMembership tenantMembership) => AddCalled = true;
        public Task<IReadOnlyCollection<TenantMembership>> GetActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyCollection<TenantMembership>>([]);
        public Task<TenantMembership?> GetActiveByUserAndTenantIdAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantMembership?>(null);
        public Task<bool> HasActiveOwnerAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task<TenantMembership?> GetByUserAndTenantIdAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantMembership?>(null);
        public Task<TenantMembership?> GetByIdAsync(Guid membershipId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantMembership?>(null);
        public Task<TenantMembership?> GetActiveOwnerAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<TenantMembership?>(null);
    }

    private sealed class StubPasswordService : IPasswordService
    {
        public bool VerifyPassword(string password, string hashedPassword) => false;
        public string HashPassword(string password) => "hashed-password";
    }

    private sealed class StubOutbox : IIdentityIntegrationOutbox
    {
        public int MessagesCount { get; private set; }
        public void Add<TPayload>(IntegrationEventEnvelope<TPayload> envelope, string? partitionKey = null) => MessagesCount++;
    }

    private sealed class StubExecutionContext : IExecutionContext
    {
        public bool IsInitialized => true;
        public Guid? TenantId => null;
        public Guid? ActorId => null;
        public Guid CorrelationId { get; } = Guid.NewGuid();
        public Guid? MessageId => null;
        public ExecutionContextSource Source => ExecutionContextSource.Http;
    }

    private sealed class StubUnitOfWork : IIdentityUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default) =>
            operation(cancellationToken);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
