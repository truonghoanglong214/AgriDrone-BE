using AgriDrone.Modules.Farms.Domain.Farms;
using AgriDrone.Modules.Identity.Domain.SystemManagers;
using AgriDrone.Modules.Identity.Domain.Tenants;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Persistence.Pagination;
using AgriDrone.SharedKernel.Application.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Database.Surveys;

internal sealed class V3SystemAdminSurveyOrderQueries(
    AgriDroneSchemaDbContext context,
    TimeProvider? timeProvider = null)
    : IV3SystemAdminSurveyOrderQueries
{
    public async Task<PagedResult<V3SystemAdminSurveyOrderItem>> GetPageAsync(
        V3SystemAdminSurveyOrderFilter filter,
        PagedRequest page,
        CancellationToken cancellationToken)
    {
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var orders = await SelectOrders(filter).ToPagedResultAsync(page, cancellationToken);
        var orderScopes = orders.Items.Select(o => (o.SurveyOrderId, o.CurrentInvoiceRevisionId)).ToArray();
        var enrichment = await V3OrderSummaryEnrichment.LoadAsync(context, orderScopes, cancellationToken);

        return new PagedResult<V3SystemAdminSurveyOrderItem>(
            orders.Items.Select(order => order.ToItem(now, enrichment)).ToArray(),
            orders.PageNumber,
            orders.PageSize,
            orders.TotalCount);
    }

    public async Task<V3SystemAdminSurveyOrderDetail?> GetByIdAsync(
        Guid surveyOrderId,
        CancellationToken cancellationToken)
    {
        var row = await SelectOrders(new V3SystemAdminSurveyOrderFilter(OrderId: surveyOrderId))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
            return null;

        var enrichment = await V3OrderSummaryEnrichment.LoadAsync(
            context, [(row.SurveyOrderId, row.CurrentInvoiceRevisionId)], cancellationToken);
        var orderAttempts = enrichment.GetAttempts(row.SurveyOrderId);

        var scopedOrder = context.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.Id == surveyOrderId && order.Scope == ContractScope.V3);
        var currentAppointment = await SystemManagerSurveyOrderQueries.SelectCurrentAppointments(scopedOrder)
            .Select(a => new TenantOwnerCurrentAppointmentItem(
                a.Id,
                a.Purpose,
                a.ProposedStartAt,
                a.ProposedEndAt,
                a.Status,
                a.Version,
                null))
            .SingleOrDefaultAsync(cancellationToken);

        if (currentAppointment is not null)
        {
            currentAppointment = currentAppointment with
            {
                FlightType = V3OrderFlightRules.ResolveAppointmentFlightType(currentAppointment.Purpose, orderAttempts)
            };
        }

        Guid? assignedManagerProfileId = row.AssignedManagerProfileId;
        string? assignedManagerName = null;
        if (assignedManagerProfileId is Guid managerProfileId)
        {
            assignedManagerName = await (
                from profile in context.Set<SystemManagerProfile>().AsNoTracking()
                join user in context.Set<User>().AsNoTracking() on profile.UserId equals user.Id
                where profile.Id == managerProfileId
                select user.FullName)
                .SingleOrDefaultAsync(cancellationToken);
        }
        else
        {
            var farmManager = await (
                from assignment in context.Set<FarmManagerAssignment>().AsNoTracking()
                join profile in context.Set<SystemManagerProfile>().AsNoTracking()
                    on assignment.SystemManagerProfileId equals profile.Id
                join user in context.Set<User>().AsNoTracking()
                    on profile.UserId equals user.Id
                where assignment.TenantId == row.TenantId
                      && assignment.FarmId == row.FarmId
                      && assignment.EndedAt == null
                select new { ProfileId = profile.Id, user.FullName })
                .SingleOrDefaultAsync(cancellationToken);

            if (farmManager is not null)
            {
                assignedManagerProfileId = farmManager.ProfileId;
                assignedManagerName = farmManager.FullName;
            }
        }

        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var item = row.ToItem(now, enrichment);
        return new V3SystemAdminSurveyOrderDetail(
            SurveyOrderId: item.SurveyOrderId,
            OrderNumber: item.OrderNumber,
            TenantId: item.TenantId,
            TenantName: item.TenantName,
            FarmId: item.FarmId,
            FarmName: item.FarmName,
            FarmCode: item.FarmCode,
            ServiceCode: item.ServiceCode,
            ServiceName: item.ServiceName,
            RequestKind: item.RequestKind,
            Status: item.Status,
            OrderVersion: item.OrderVersion,
            FlightCount: item.FlightCount,
            CompletedFlightCount: item.CompletedFlightCount,
            PricePerPole: item.PricePerPole,
            MappingPricePerPole: item.MappingPricePerPole,
            PlantHealthPricePerPole: item.PlantHealthPricePerPole,
            MappingPoleCount: item.MappingPoleCount,
            PlantHealthPoleCount: item.PlantHealthPoleCount,
            MappingSubtotal: item.MappingSubtotal,
            PlantHealthSubtotal: item.PlantHealthSubtotal,
            DepositAmount: item.DepositAmount,
            Currency: item.Currency,
            InvoiceTotalAmount: item.InvoiceTotalAmount,
            PaidAmount: item.PaidAmount,
            DueAmount: item.DueAmount,
            CreatedAt: item.CreatedAt,
            UpdatedAt: item.UpdatedAt,
            CurrentAppointment: currentAppointment,
            Flights: V3OrderFlightRules.MapFlights(orderAttempts),
            AssignedManagerProfileId: assignedManagerProfileId,
            AssignedManagerName: assignedManagerName,
            CurrentManagerAssignmentId: row.CurrentManagerAssignmentId,
            AssignmentStatus: row.AssignmentStatus,
            AssignedAt: row.AssignedAt,
            AcceptedAt: row.AcceptedAt,
            CheckedOutAt: row.CheckedOutAt,
            FlightDeadlineDays: row.FlightDeadlineDays,
            InitialFlightDeadlineAt: row.InitialFlightDeadlineAt,
            CurrentFlightDeadlineAt: row.CurrentFlightDeadlineAt,
            DeadlineLocalDate: row.DeadlineLocalDate,
            DeadlineTimeZoneId: row.DeadlineTimeZoneId,
            IsDeadlineOverdue: item.IsDeadlineOverdue,
            PricingConfigId: item.PricingConfigId,
            PricingConfigVersion: item.PricingConfigVersion,
            DistanceKm: item.DistanceKm,
            DistanceSource: item.DistanceSource,
            MinimumTripFee: item.MinimumTripFee,
            TravelFee: item.TravelFee,
            DepositServicePart: item.DepositServicePart);
    }

    private IQueryable<AdminOrderProjection> SelectOrders(V3SystemAdminSurveyOrderFilter filter)
    {
        var orderNumberTerm = string.IsNullOrWhiteSpace(filter.OrderNumber)
            ? null
            : EscapeLikePattern(filter.OrderNumber.Trim());
        var serviceCodeUpper = string.IsNullOrWhiteSpace(filter.ServiceCode)
            ? null
            : filter.ServiceCode.Trim().ToUpperInvariant();

        var scopedOrders = context.Set<SurveyOrder>().AsNoTracking()
            .Where(order => order.Scope == ContractScope.V3);

        if (filter.OrderId.HasValue)
            scopedOrders = scopedOrders.Where(order => order.Id == filter.OrderId.Value);
        if (orderNumberTerm is not null)
            scopedOrders = scopedOrders.Where(order => EF.Functions.ILike(order.OrderNumber, $"%{orderNumberTerm}%", "\\"));
        if (filter.Status.HasValue)
            scopedOrders = scopedOrders.Where(order => order.Status == filter.Status.Value);
        if (filter.TenantId.HasValue)
            scopedOrders = scopedOrders.Where(order => order.TenantId == filter.TenantId.Value);
        if (filter.FarmId.HasValue)
            scopedOrders = scopedOrders.Where(order => order.FarmId == filter.FarmId.Value);
        if (filter.CreatedFromUtc.HasValue)
            scopedOrders = scopedOrders.Where(order => order.CreatedAt >= filter.CreatedFromUtc.Value);
        if (filter.CreatedToExclusiveUtc.HasValue)
            scopedOrders = scopedOrders.Where(order => order.CreatedAt < filter.CreatedToExclusiveUtc.Value);

        var tenants = context.Set<Tenant>().AsNoTracking();
        var farms = context.Set<Farm>().AsNoTracking();
        var services = context.Set<SurveyService>().AsNoTracking();
        var snapshots = context.Set<SurveyOrderCommercialSnapshot>().AsNoTracking();
        var requests = context.Set<SurveyRequest>().AsNoTracking();
        var deposits = context.Set<SurveyDepositObligation>().AsNoTracking();
        var invoices = context.Set<SurveyInvoiceRevision>().AsNoTracking();
        var managerAssignments = context.Set<SurveyOrderManagerAssignment>().AsNoTracking();

        return from order in scopedOrders
               join tenant in tenants on order.TenantId equals tenant.Id
               join farm in farms on new { order.TenantId, order.FarmId } equals new { farm.TenantId, FarmId = farm.Id }
               join service in services on order.SurveyServiceId equals service.Id
               join snapshot in snapshots on order.Id equals snapshot.SurveyOrderId into snapshotJoin
               from commercial in snapshotJoin.DefaultIfEmpty()
               join request in requests on order.SurveyRequestId equals request.Id into requestJoin
               from surveyRequest in requestJoin.DefaultIfEmpty()
               join deposit in deposits on order.DepositObligationId equals deposit.Id into depositJoin
               from depositObligation in depositJoin.DefaultIfEmpty()
               join invoice in invoices on order.CurrentInvoiceRevisionId equals invoice.Id into invoiceJoin
               from currentInvoice in invoiceJoin.DefaultIfEmpty()
               join assignment in managerAssignments on order.CurrentManagerAssignmentId equals assignment.Id into assignmentJoin
               from currentAssignment in assignmentJoin.DefaultIfEmpty()
               where service.Scope == ContractScope.V3
                     && (serviceCodeUpper == null || service.Code == serviceCodeUpper)
               orderby order.UpdatedAt descending, order.CreatedAt descending, order.Id descending
               select new AdminOrderProjection(
                   order.Id,
                   order.OrderNumber,
                   order.TenantId,
                   tenant.Name,
                   farm.Id,
                   farm.Name,
                   farm.Code,
                   service.Code,
                   service.Name,
                   surveyRequest == null ? null : (SurveyRequestKind?)surveyRequest.Kind,
                   order.Status,
                   order.Version,
                   commercial == null ? null : (decimal?)commercial.PricePerPole,
                   commercial == null ? null : commercial.MappingPricePerPole,
                   commercial == null ? null : commercial.PlantHealthPricePerPole,
                   currentInvoice != null
                       ? (int?)currentInvoice.VerifiedBillablePoleCount
                       : order.VerifiedBillablePoleCount,
                   currentInvoice == null ? null : currentInvoice.PlantHealthPoleCount,
                   depositObligation != null
                       ? (decimal?)depositObligation.Amount
                       : commercial == null ? null : (decimal?)commercial.DepositAmount,
                   commercial != null ? commercial.Currency : (order.Currency ?? "VND"),
                   order.CurrentInvoiceRevisionId,
                   currentInvoice == null ? null : (decimal?)currentInvoice.TotalAmount,
                   order.CreatedAt,
                   order.UpdatedAt,
                   order.AssignedSystemManagerProfileId,
                   order.CurrentManagerAssignmentId,
                   currentAssignment == null ? null : (SurveyOrderManagerAssignmentStatus?)currentAssignment.Status,
                   currentAssignment == null ? null : currentAssignment.AssignedAt,
                   currentAssignment == null ? null : currentAssignment.AcceptedAt,
                   currentAssignment == null ? null : currentAssignment.CheckedOutAt,
                   currentAssignment == null ? null : currentAssignment.FlightDeadlineDays,
                   currentAssignment == null ? null : currentAssignment.InitialFlightDeadlineAt,
                   currentAssignment == null ? null : currentAssignment.CurrentFlightDeadlineAt,
                   currentAssignment == null ? null : currentAssignment.DeadlineLocalDate,
                   currentAssignment == null ? null : currentAssignment.DeadlineTimeZoneId,
                   commercial == null ? null : commercial.PricingConfigId,
                   commercial == null ? null : commercial.PricingConfigVersion,
                   commercial == null ? null : commercial.DistanceKm,
                   commercial == null ? null : commercial.DistanceSource,
                   commercial == null ? null : commercial.MinimumTripFee,
                   commercial == null ? null : commercial.TravelFee,
                   commercial == null ? null : commercial.DepositServicePart);
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record AdminOrderProjection(
        Guid SurveyOrderId,
        string OrderNumber,
        Guid TenantId,
        string TenantName,
        Guid FarmId,
        string FarmName,
        string? FarmCode,
        string ServiceCode,
        string ServiceName,
        SurveyRequestKind? RequestKind,
        SurveyOrderStatus Status,
        uint OrderVersion,
        decimal? PricePerPole,
        decimal? MappingPricePerPole,
        decimal? PlantHealthPricePerPole,
        int? MappingPoleCount,
        int? PlantHealthPoleCount,
        decimal? DepositAmount,
        string Currency,
        Guid? CurrentInvoiceRevisionId,
        decimal? InvoiceTotalAmount,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        Guid? AssignedManagerProfileId,
        Guid? CurrentManagerAssignmentId,
        SurveyOrderManagerAssignmentStatus? AssignmentStatus,
        DateTimeOffset? AssignedAt,
        DateTimeOffset? AcceptedAt,
        DateTimeOffset? CheckedOutAt,
        int? FlightDeadlineDays,
        DateTimeOffset? InitialFlightDeadlineAt,
        DateTimeOffset? CurrentFlightDeadlineAt,
        DateOnly? DeadlineLocalDate,
        string? DeadlineTimeZoneId,
        Guid? PricingConfigId,
        int? PricingConfigVersion,
        decimal? DistanceKm,
        string? DistanceSource,
        decimal? MinimumTripFee,
        decimal? TravelFee,
        decimal? DepositServicePart)
    {
        public V3SystemAdminSurveyOrderItem ToItem(DateTimeOffset now, V3OrderSummaryEnrichment enrichment)
        {
            var orderAttempts = enrichment.GetAttempts(SurveyOrderId);
            var (flightCount, completedFlightCount) = V3OrderFlightRules.CountFlights(orderAttempts);
            var paidAmount = enrichment.GetPaidAmount(SurveyOrderId);
            decimal? dueAmount = InvoiceTotalAmount.HasValue
                ? Status == SurveyOrderStatus.Completed
                    ? 0m
                    : Math.Max(0m, InvoiceTotalAmount.Value - paidAmount)
                : null;

            var isCombo = string.Equals(ServiceCode, "COMBO", StringComparison.OrdinalIgnoreCase);
            var mapRate = isCombo ? MappingPricePerPole : null;
            var healthRate = isCombo ? PlantHealthPricePerPole : null;
            var healthPoles = isCombo ? PlantHealthPoleCount : null;
            decimal? mapSubtotal = isCombo && MappingPoleCount.HasValue && mapRate.HasValue
                ? MappingPoleCount.Value * mapRate.Value
                : null;
            decimal? healthSubtotal = isCombo && healthPoles.HasValue && healthRate.HasValue
                ? healthPoles.Value * healthRate.Value
                : null;

            return new V3SystemAdminSurveyOrderItem(
                SurveyOrderId: SurveyOrderId,
                OrderNumber: OrderNumber,
                TenantId: TenantId,
                TenantName: TenantName,
                FarmId: FarmId,
                FarmName: FarmName,
                FarmCode: FarmCode,
                ServiceCode: ServiceCode,
                ServiceName: ServiceName,
                RequestKind: V3OrderFlightRules.MapRequestKind(RequestKind),
                Status: Status,
                OrderVersion: OrderVersion,
                FlightCount: flightCount,
                CompletedFlightCount: completedFlightCount,
                PricePerPole: PricePerPole,
                MappingPricePerPole: mapRate,
                PlantHealthPricePerPole: healthRate,
                MappingPoleCount: MappingPoleCount,
                PlantHealthPoleCount: healthPoles,
                MappingSubtotal: mapSubtotal,
                PlantHealthSubtotal: healthSubtotal,
                DepositAmount: DepositAmount,
                Currency: Currency,
                InvoiceTotalAmount: InvoiceTotalAmount,
                PaidAmount: paidAmount,
                DueAmount: dueAmount,
                CreatedAt: CreatedAt,
                UpdatedAt: UpdatedAt,
                CurrentManagerAssignmentId: CurrentManagerAssignmentId,
                AssignmentStatus: AssignmentStatus,
                FlightDeadlineDays: FlightDeadlineDays,
                CurrentFlightDeadlineAt: CurrentFlightDeadlineAt,
                IsDeadlineOverdue: CurrentFlightDeadlineAt.HasValue && now > CurrentFlightDeadlineAt.Value,
                PricingConfigId: PricingConfigId,
                PricingConfigVersion: PricingConfigVersion,
                DistanceKm: DistanceKm,
                DistanceSource: DistanceSource,
                MinimumTripFee: MinimumTripFee,
                TravelFee: TravelFee,
                DepositServicePart: DepositServicePart);
        }
    }
}
