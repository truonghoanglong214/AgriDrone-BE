using AgriDrone.Database.Notifications;
using AgriDrone.IntegrationContracts.Surveys;
using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Notifications.Application.Web;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class SurveyRealtimeAudienceReader(AgriDroneSchemaDbContext db) : ISurveyRealtimeAccess
{
    public Task<bool> CanManagerReadOrderAsync(
        Guid userId, Guid orderId, Guid farmId, CancellationToken cancellationToken) =>
        ManagedV3Orders(userId).AnyAsync(order => order.Id == orderId && order.FarmId == farmId, cancellationToken);

    public async Task<SurveyRealtimeDelivery> ResolveAsync(
        IReadOnlyCollection<SurveyRealtimeSignal> signals,
        WebNotificationScope[] subscribers,
        CancellationToken cancellationToken)
    {
        var orderChanges = signals
            .Where(signal => signal.Type is SurveyRealtimeChange.Order or SurveyRealtimeChange.Payment or SurveyRealtimeChange.Result)
            .GroupBy(signal => signal.ResourceId)
            .ToDictionary(group => group.Key, group => group.Select(signal => signal.Type).ToHashSet());
        var removals = signals.Where(signal => signal.Type == SurveyRealtimeSignal.ManagerRemoved && signal.PreviousManagerId.HasValue)
            .ToLookup(signal => signal.PreviousManagerId!.Value, signal => signal.ResourceId);

        var assignmentChanges = await ReadAssignmentChangesAsync(Keys(signals, SurveyRealtimeSignal.FarmAssignment), cancellationToken);
        var earlierAssignments = assignmentChanges.Where(change => change.PreviousManagerId.HasValue)
            .ToLookup(change => change.PreviousManagerId!.Value, change => change.OrderId);
        foreach (var change in assignmentChanges)
            AddChange(orderChanges, change.OrderId, SurveyRealtimeChange.Order);

        var caseIds = Keys(signals, SurveyRealtimeChange.QualityRefund);
        if (caseIds.Length != 0)
        {
            var refundOrders = await db.Set<QualityRefundCase>().AsNoTracking()
                .Where(item => caseIds.Contains(item.Id) && item.V3PublicationId != null)
                .Select(item => item.SurveyOrderId).Distinct().ToListAsync(cancellationToken);
            foreach (var orderId in refundOrders)
                AddChange(orderChanges, orderId, SurveyRealtimeChange.QualityRefund);
        }

        Guid[] adminIds = subscribers.Where(scope => scope.IsSystemAdmin && scope.TenantId == null)
            .Select(scope => scope.UserId).Distinct().ToArray();
        var activeAdmins = adminIds.Length == 0 ? [] : (await WebNotificationRecipients
            .ActiveUsersWithRole(db, SystemRoleCodes.SystemAdmin).Where(id => adminIds.Contains(id))
            .ToListAsync(cancellationToken)).ToHashSet();
        var requests = activeAdmins.Count == 0 ? [] :
            await ReadRequestsAsync(Keys(signals, SurveyRealtimeChange.Request), cancellationToken);
        var releases = await ReadReleaseOrdersAsync(Keys(signals, SurveyRealtimeChange.Result), cancellationToken);

        Guid[] relevantOrderIds = [.. orderChanges.Keys.Concat(removals.SelectMany(group => group)).Distinct()];
        var orders = relevantOrderIds.Length == 0 ? [] : await ReadOrdersAsync(relevantOrderIds, cancellationToken);
        var existingOrderIds = orders.Select(order => order.Id).ToHashSet();

        var deliveries = new List<(WebNotificationScope Scope, SurveyRealtimeChange Change)>();
        var managersToRefresh = new HashSet<Guid>();
        foreach (var subscriber in subscribers)
        {
            if (subscriber.TenantId is Guid tenantId)
            {
                var tenantOrders = orders.Where(order => order.TenantId == tenantId && orderChanges.ContainsKey(order.Id)).ToArray();
                if (tenantOrders.Length != 0 && await IsCurrentOwnerAsync(subscriber.UserId, tenantId, cancellationToken))
                {
                    foreach (var order in tenantOrders)
                        AddOrderDeliveries(subscriber, order, isOwner: true);
                }
                continue;
            }

            var isAdmin = subscriber.IsSystemAdmin && activeAdmins.Contains(subscriber.UserId);
            if (isAdmin)
                deliveries.AddRange(requests.Select(requestId =>
                    (subscriber, new SurveyRealtimeChange(SurveyRealtimeChange.Request, RequestId: requestId))));

            var managed = subscriber.IsSystemManager && relevantOrderIds.Length != 0
                ? (await ManagedV3Orders(subscriber.UserId).Where(order => relevantOrderIds.Contains(order.Id))
                    .Select(order => order.Id).ToListAsync(cancellationToken)).ToHashSet()
                : [];
            if (subscriber.IsSystemManager && removals[subscriber.UserId].Concat(earlierAssignments[subscriber.UserId])
                    .Any(orderId => existingOrderIds.Contains(orderId) && !managed.Contains(orderId)))
            {
                managersToRefresh.Add(subscriber.UserId);
                continue;
            }

            foreach (var order in orders)
            {
                if (orderChanges.ContainsKey(order.Id) && (isAdmin || managed.Contains(order.Id)))
                    AddOrderDeliveries(subscriber, order, isOwner: false);
            }
        }

        return new SurveyRealtimeDelivery(deliveries, managersToRefresh);

        void AddOrderDeliveries(WebNotificationScope scope, SurveyOrderResource order, bool isOwner)
        {
            foreach (var type in orderChanges[order.Id])
            {
                if (type != SurveyRealtimeChange.Result || (isOwner && releases.Contains(order.Id)))
                    deliveries.Add((scope, new SurveyRealtimeChange(type, OrderId: order.Id, FarmId: order.FarmId)));
            }
        }
    }

    private static Guid[] Keys(IEnumerable<SurveyRealtimeSignal> signals, string type) =>
        signals.Where(signal => signal.Type == type).Select(signal => signal.ResourceId).Distinct().ToArray();

    private static void AddChange(Dictionary<Guid, HashSet<string>> orderChanges, Guid orderId, string type)
    {
        if (!orderChanges.TryGetValue(orderId, out var types))
        {
            types = [];
            orderChanges.Add(orderId, types);
        }
        types.Add(type);
    }

    private IQueryable<SurveyOrder> ManagedV3Orders(Guid userId) =>
        WebNotificationRecipients.ManagedActiveOrdersForUser(db, userId).Where(order => order.Scope == ContractScope.V3);

    private Task<bool> IsCurrentOwnerAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken) =>
        db.Set<TenantMembership>().AsNoTracking().AnyAsync(membership => membership.UserId == userId &&
            membership.TenantId == tenantId && membership.Role == TenantMemberRole.Owner &&
            membership.Status == GeneralStatus.Active && membership.Tenant.Status == GeneralStatus.Active &&
            membership.Tenant.DeletedAt == null && membership.User.Status == UserStatus.Active &&
            membership.User.DeletedAt == null, cancellationToken);

    private Task<List<Guid>> ReadRequestsAsync(Guid[] requestIds, CancellationToken cancellationToken) =>
        requestIds.Length == 0 ? Task.FromResult(new List<Guid>()) : db.Set<SurveyRequestQuoteSnapshot>().AsNoTracking()
            .Where(quote => requestIds.Contains(quote.SurveyRequestId))
            .Select(quote => quote.SurveyRequestId).Distinct().ToListAsync(cancellationToken);

    private Task<List<Guid>> ReadReleaseOrdersAsync(Guid[] orderIds, CancellationToken cancellationToken) =>
        orderIds.Length == 0 ? Task.FromResult(new List<Guid>()) : db.Database.SqlQuery<Guid>($"""
            SELECT survey_order_id AS "Value" FROM survey.v3_survey_releases WHERE survey_order_id = ANY({orderIds})
            """).ToListAsync(cancellationToken);

    private Task<List<AssignmentChange>> ReadAssignmentChangesAsync(Guid[] assignmentIds, CancellationToken cancellationToken) =>
        assignmentIds.Length == 0 ? Task.FromResult(new List<AssignmentChange>()) :
            (from assignment in db.Set<FarmManagerAssignment>().AsNoTracking()
             join order in db.Set<SurveyOrder>().AsNoTracking()
                on new { assignment.TenantId, assignment.FarmId } equals new { order.TenantId, order.FarmId }
             where assignmentIds.Contains(assignment.Id) && order.Scope == ContractScope.V3 &&
                   order.AssignedSystemManagerProfileId == null
             select new AssignmentChange(order.Id,
                 assignment.EndedAt.HasValue ? assignment.SystemManagerProfile.UserId : (Guid?)null))
            .ToListAsync(cancellationToken);

    private Task<List<SurveyOrderResource>> ReadOrdersAsync(Guid[] ids, CancellationToken cancellationToken) =>
        (from order in db.Set<SurveyOrder>().AsNoTracking()
         join farm in db.Set<Farm>().AsNoTracking()
            on new { order.TenantId, order.FarmId } equals new { farm.TenantId, FarmId = farm.Id }
         join service in db.Set<SurveyService>().AsNoTracking() on order.SurveyServiceId equals service.Id
         where ids.Contains(order.Id) && order.Scope == ContractScope.V3 && farm.DeletedAt == null && service.Scope == ContractScope.V3
         select new SurveyOrderResource(order.Id, order.TenantId, order.FarmId)).ToListAsync(cancellationToken);

    private sealed record AssignmentChange(Guid OrderId, Guid? PreviousManagerId);
    private sealed record SurveyOrderResource(Guid Id, Guid TenantId, Guid FarmId);
}

internal sealed record SurveyRealtimeDelivery(
    IReadOnlyList<(WebNotificationScope Scope, SurveyRealtimeChange Change)> Changes,
    IReadOnlySet<Guid> ManagersToRefresh);
