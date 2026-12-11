using System.Data.Common;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.TenantInvitations;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal static class SurveyCustomerEmailRecipientLookup
{
    private const string DefaultFarmName = "Trang trại AgriDrone";
    private const string DefaultServiceName = "Dịch vụ khảo sát";

    private sealed record OrderLookupInfo(
        Guid Id,
        string OrderNumber,
        Guid TenantId,
        Guid SurveyRequestId,
        string FarmName,
        string ServiceName);

    public static async Task<SurveyCustomerEmailContext?> ResolveForOrderAsync(
        AgriDroneSchemaDbContext dbContext,
        Guid orderId,
        CancellationToken cancellationToken = default)
    {
        var orderInfo = await ReadOrderInfoAsync(dbContext, orderId, cancellationToken);
        if (orderInfo is null)
        {
            return null;
        }

        return await ResolveOrderContactAsync(dbContext, orderInfo, cancellationToken);
    }

    public static async Task<SurveyCustomerEmailContext?> ResolveForQualityRefundAsync(
        AgriDroneSchemaDbContext dbContext,
        Guid refundCaseId,
        CancellationToken cancellationToken = default)
    {
        var refundCase = await dbContext.Set<QualityRefundCase>()
            .AsNoTracking()
            .Where(item => item.Id == refundCaseId)
            .Select(item => new
            {
                item.SurveyOrderId,
                item.ReportedBy
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (refundCase is null)
        {
            return null;
        }

        var orderInfo = await ReadOrderInfoAsync(dbContext, refundCase.SurveyOrderId, cancellationToken);
        if (orderInfo is null)
        {
            return null;
        }

        var reporter = await dbContext.Set<User>()
            .AsNoTracking()
            .Where(user => user.Id == refundCase.ReportedBy &&
                           user.Status == UserStatus.Active &&
                           user.DeletedAt == null)
            .Select(user => new
            {
                user.Email,
                user.FullName
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (reporter is not null && !string.IsNullOrWhiteSpace(reporter.Email))
        {
            var email = reporter.Email.Trim();
            var displayName = string.IsNullOrWhiteSpace(reporter.FullName)
                ? email
                : reporter.FullName.Trim();

            return new SurveyCustomerEmailContext(
                Email: email,
                DisplayName: displayName,
                OrderNumber: orderInfo.OrderNumber,
                FarmName: orderInfo.FarmName,
                ServiceName: orderInfo.ServiceName,
                TenantId: orderInfo.TenantId);
        }

        return await ResolveOrderContactAsync(dbContext, orderInfo, cancellationToken);
    }

    private static async Task<OrderLookupInfo?> ReadOrderInfoAsync(
        AgriDroneSchemaDbContext dbContext,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        var raw = await (
            from order in dbContext.Set<SurveyOrder>().AsNoTracking()
            join farm in dbContext.Set<Farm>().AsNoTracking() on order.FarmId equals farm.Id into farmJoin
            from farm in farmJoin.DefaultIfEmpty()
            join service in dbContext.Set<SurveyService>().AsNoTracking() on order.SurveyServiceId equals service.Id into serviceJoin
            from service in serviceJoin.DefaultIfEmpty()
            where order.Id == orderId
            select new
            {
                order.Id,
                order.OrderNumber,
                order.TenantId,
                order.SurveyRequestId,
                FarmName = farm != null ? farm.Name : null,
                ServiceName = service != null ? service.Name : null,
                ServiceCode = service != null ? service.Code : null
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (raw is null)
        {
            return null;
        }

        var farmName = string.IsNullOrWhiteSpace(raw.FarmName)
            ? DefaultFarmName
            : raw.FarmName.Trim();
        var serviceName = !string.IsNullOrWhiteSpace(raw.ServiceName)
            ? raw.ServiceName.Trim()
            : !string.IsNullOrWhiteSpace(raw.ServiceCode)
                ? raw.ServiceCode.Trim()
                : DefaultServiceName;

        return new OrderLookupInfo(
            raw.Id,
            raw.OrderNumber,
            raw.TenantId,
            raw.SurveyRequestId,
            farmName,
            serviceName);
    }

    private static async Task<SurveyCustomerEmailContext?> ResolveOrderContactAsync(
        AgriDroneSchemaDbContext dbContext,
        OrderLookupInfo orderInfo,
        CancellationToken cancellationToken)
    {
        var activeOwner = await (
            from membership in dbContext.Set<TenantMembership>().AsNoTracking()
            join user in dbContext.Set<User>().AsNoTracking() on membership.UserId equals user.Id
            join tenant in dbContext.Set<Tenant>().AsNoTracking() on membership.TenantId equals tenant.Id
            where membership.TenantId == orderInfo.TenantId
                  && membership.Role == TenantMemberRole.Owner
                  && membership.Status == GeneralStatus.Active
                  && user.Status == UserStatus.Active
                  && user.DeletedAt == null
                  && tenant.Status == GeneralStatus.Active
                  && tenant.DeletedAt == null
            orderby user.CreatedAt
            select new
            {
                user.Email,
                user.FullName
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (activeOwner is not null && !string.IsNullOrWhiteSpace(activeOwner.Email))
        {
            var email = activeOwner.Email.Trim();
            var displayName = string.IsNullOrWhiteSpace(activeOwner.FullName)
                ? email
                : activeOwner.FullName.Trim();

            return new SurveyCustomerEmailContext(
                Email: email,
                DisplayName: displayName,
                OrderNumber: orderInfo.OrderNumber,
                FarmName: orderInfo.FarmName,
                ServiceName: orderInfo.ServiceName,
                TenantId: orderInfo.TenantId);
        }

        var applicant = await dbContext.Set<SurveyRequest>()
            .AsNoTracking()
            .Where(request => request.Id == orderInfo.SurveyRequestId)
            .Select(request => new
            {
                request.ApplicantEmail,
                request.ApplicantName
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (applicant is not null && !string.IsNullOrWhiteSpace(applicant.ApplicantEmail))
        {
            var email = applicant.ApplicantEmail.Trim();
            var displayName = string.IsNullOrWhiteSpace(applicant.ApplicantName)
                ? email
                : applicant.ApplicantName.Trim();

            return new SurveyCustomerEmailContext(
                Email: email,
                DisplayName: displayName,
                OrderNumber: orderInfo.OrderNumber,
                FarmName: orderInfo.FarmName,
                ServiceName: orderInfo.ServiceName,
                TenantId: orderInfo.TenantId);
        }

        var pendingInvitation = await dbContext.Set<TenantInvitation>()
            .AsNoTracking()
            .Where(invitation =>
                invitation.TenantId == orderInfo.TenantId &&
                invitation.Role == TenantMemberRole.Owner &&
                invitation.Status == TenantInvitationStatus.Pending)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .Select(invitation => new
            {
                invitation.Email,
                invitation.PresetFullName
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (pendingInvitation is not null && !string.IsNullOrWhiteSpace(pendingInvitation.Email))
        {
            var email = pendingInvitation.Email.Trim();
            var displayName = string.IsNullOrWhiteSpace(pendingInvitation.PresetFullName)
                ? email
                : pendingInvitation.PresetFullName.Trim();

            return new SurveyCustomerEmailContext(
                Email: email,
                DisplayName: displayName,
                OrderNumber: orderInfo.OrderNumber,
                FarmName: orderInfo.FarmName,
                ServiceName: orderInfo.ServiceName,
                TenantId: orderInfo.TenantId);
        }

        return null;
    }
}

internal sealed class SurveyCustomerEmailRecipientResolver(
    DbContextOptions<AgriDroneSchemaDbContext> options) : ISurveyCustomerEmailRecipientResolver
{
    public async Task<SurveyCustomerEmailContext?> ResolveForOrderAsync(
        Guid orderId,
        DbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = new AgriDroneSchemaDbContext(options);
        if (transaction?.Connection is not null)
        {
            db.Database.SetDbConnection(transaction.Connection);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
        }

        return await SurveyCustomerEmailRecipientLookup.ResolveForOrderAsync(
            db, orderId, cancellationToken);
    }

    public async Task<SurveyCustomerEmailContext?> ResolveForQualityRefundAsync(
        Guid refundCaseId,
        DbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = new AgriDroneSchemaDbContext(options);
        if (transaction?.Connection is not null)
        {
            db.Database.SetDbConnection(transaction.Connection);
            await db.Database.UseTransactionAsync(transaction, cancellationToken);
        }

        return await SurveyCustomerEmailRecipientLookup.ResolveForQualityRefundAsync(
            db, refundCaseId, cancellationToken);
    }
}
