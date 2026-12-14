using AgriDrone.Modules.Surveys.Application.Abstractions.Invoices;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Invoices.GetTenantOwnerSurveyOrderInvoice;
using AgriDrone.Modules.Surveys.Application.Features.Reports;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Pagination;
using FluentValidation;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Orders.GetV3SystemAdminOrders;

public sealed record GetV3SystemAdminOrdersQuery(
    int PageNumber,
    int PageSize,
    Guid? OrderId,
    string? OrderNumber,
    SurveyOrderStatus? Status,
    Guid? TenantId,
    Guid? FarmId,
    string? ServiceCode,
    int? Year = null,
    int? Month = null,
    int? Quarter = null)
    : IRequest<Result<PagedResult<V3SystemAdminSurveyOrderItem>>>;

public sealed record GetV3SystemAdminOrderQuery(Guid SurveyOrderId)
    : IRequest<Result<V3SystemAdminSurveyOrderDetail>>;

public sealed record GetV3SystemAdminOrderInvoiceQuery(Guid SurveyOrderId)
    : IRequest<Result<TenantOwnerSurveyOrderInvoiceResponse>>;

internal sealed class GetV3SystemAdminOrdersQueryValidator : AbstractValidator<GetV3SystemAdminOrdersQuery>
{
    public GetV3SystemAdminOrdersQueryValidator()
    {
        RuleFor(query => query.PageNumber).GreaterThan(0);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query)
            .Must(query => (query.PageNumber - 1L) * query.PageSize <= int.MaxValue)
            .WithMessage("The requested page exceeds the supported offset.");
        RuleFor(query => query.Status)
            .Must(status => !status.HasValue || SurveyOrder.IsV3Status(status.Value))
            .WithMessage("Status is not supported for V3 orders.");
        RuleFor(query => query.OrderNumber)
            .MaximumLength(40)
            .When(query => !string.IsNullOrWhiteSpace(query.OrderNumber));
        RuleFor(query => query.ServiceCode)
            .Must(code =>
            {
                if (string.IsNullOrWhiteSpace(code)) return true;
                var normalized = code.Trim().ToUpperInvariant();
                return normalized is "MAP" or "COMBO";
            })
            .WithMessage("ServiceCode must be MAP or COMBO.");
        RuleFor(query => query)
            .Must(query =>
            {
                if (!query.Year.HasValue && !query.Month.HasValue && !query.Quarter.HasValue)
                    return true;
                return query.Year.HasValue &&
                    FinancialReportPeriod.TryResolve(query.Year.Value, query.Month, query.Quarter, periodType: null, out _);
            })
            .WithMessage("Invalid year/month/quarter filter. Provide year (2000-9998) with optional month (1-12) or quarter (1-4), not both.");
    }
}

internal sealed class GetV3SystemAdminOrderQueryValidator : AbstractValidator<GetV3SystemAdminOrderQuery>
{
    public GetV3SystemAdminOrderQueryValidator()
    {
        RuleFor(query => query.SurveyOrderId).NotEmpty();
    }
}

internal sealed class GetV3SystemAdminOrderInvoiceQueryValidator : AbstractValidator<GetV3SystemAdminOrderInvoiceQuery>
{
    public GetV3SystemAdminOrderInvoiceQueryValidator()
    {
        RuleFor(query => query.SurveyOrderId).NotEmpty();
    }
}

internal sealed class GetV3SystemAdminOrdersQueryHandler(
    IV3SystemAdminSurveyOrderQueries queries,
    ISurveyInvoiceQueries invoiceQueries)
    : IRequestHandler<GetV3SystemAdminOrdersQuery, Result<PagedResult<V3SystemAdminSurveyOrderItem>>>,
      IRequestHandler<GetV3SystemAdminOrderQuery, Result<V3SystemAdminSurveyOrderDetail>>,
      IRequestHandler<GetV3SystemAdminOrderInvoiceQuery, Result<TenantOwnerSurveyOrderInvoiceResponse>>
{
    public async Task<Result<PagedResult<V3SystemAdminSurveyOrderItem>>> Handle(
        GetV3SystemAdminOrdersQuery request,
        CancellationToken cancellationToken)
    {
        var normalizedServiceCode = string.IsNullOrWhiteSpace(request.ServiceCode)
            ? null
            : request.ServiceCode.Trim().ToUpperInvariant();
        var normalizedOrderNumber = string.IsNullOrWhiteSpace(request.OrderNumber)
            ? null
            : request.OrderNumber.Trim();

        FinancialReportPeriod? period = null;
        if (request.Year.HasValue)
        {
            FinancialReportPeriod.TryResolve(request.Year.Value, request.Month, request.Quarter, periodType: null, out period);
        }

        var page = await queries.GetPageAsync(
            new V3SystemAdminSurveyOrderFilter(
                OrderId: request.OrderId,
                OrderNumber: normalizedOrderNumber,
                Status: request.Status,
                TenantId: request.TenantId,
                FarmId: request.FarmId,
                ServiceCode: normalizedServiceCode,
                CreatedFromUtc: period?.StartUtc,
                CreatedToExclusiveUtc: period?.EndUtc),
            new PagedRequest(request.PageNumber, request.PageSize),
            cancellationToken);
        return Result.Success(page);
    }

    public async Task<Result<V3SystemAdminSurveyOrderDetail>> Handle(
        GetV3SystemAdminOrderQuery request,
        CancellationToken cancellationToken)
    {
        var order = await queries.GetByIdAsync(request.SurveyOrderId, cancellationToken);
        return order is null
            ? Result.Failure<V3SystemAdminSurveyOrderDetail>(SurveyOrderError.NotFound(request.SurveyOrderId))
            : Result.Success(order);
    }

    public Task<Result<TenantOwnerSurveyOrderInvoiceResponse>> Handle(
        GetV3SystemAdminOrderInvoiceQuery request,
        CancellationToken cancellationToken) =>
        invoiceQueries.GetSystemAdminInvoiceAsync(request.SurveyOrderId, cancellationToken);
}

