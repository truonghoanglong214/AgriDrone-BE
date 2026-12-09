using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Application.Abstractions.Requests;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class NewCustomerDuplicateCheckQuery(
    AgriDroneSchemaDbContext dbContext) : INewCustomerDuplicateCheckQuery
{
    public async Task<NewCustomerEmailCheckResult> CheckEmailAsync(
        string normalizedEmail,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        var email = normalizedEmail.Trim().ToLowerInvariant();

        var hasActiveOwner = await (
            from membership in dbContext.Set<TenantMembership>().AsNoTracking()
            join user in dbContext.Set<User>().AsNoTracking() on membership.UserId equals user.Id
            join tenant in dbContext.Set<Tenant>().AsNoTracking() on membership.TenantId equals tenant.Id
            where user.Email == email
                  && user.Status == UserStatus.Active
                  && user.DeletedAt == null
                  && tenant.Status == GeneralStatus.Active
                  && tenant.DeletedAt == null
                  && membership.Role == TenantMemberRole.Owner
                  && membership.Status == GeneralStatus.Active
            select membership.Id)
            .AnyAsync(cancellationToken);

        var hasPendingInvitation = await (
            from invitation in dbContext.Set<TenantInvitation>().AsNoTracking()
            join tenant in dbContext.Set<Tenant>().AsNoTracking() on invitation.TenantId equals tenant.Id
            where invitation.Email == email
                  && invitation.Role == TenantMemberRole.Owner
                  && invitation.Status == TenantInvitationStatus.Pending
                  && invitation.ExpiresAt > evaluatedAt
                  && tenant.Status == GeneralStatus.Active
                  && tenant.DeletedAt == null
            select invitation.Id)
            .AnyAsync(cancellationToken);

        return new NewCustomerEmailCheckResult(hasActiveOwner, hasPendingInvitation);
    }
}
