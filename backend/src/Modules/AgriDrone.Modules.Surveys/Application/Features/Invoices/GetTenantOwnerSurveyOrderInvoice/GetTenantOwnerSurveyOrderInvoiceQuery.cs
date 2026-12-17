using AgriDrone.Modules.Surveys.Application.Abstractions.Invoices;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Surveys.Application.Features.Invoices.GetTenantOwnerSurveyOrderInvoice;

public sealed record GetTenantOwnerSurveyOrderInvoiceQuery(Guid OrderId)
    : IRequest<Result<TenantOwnerSurveyOrderInvoiceResponse>>;

public sealed record TenantOwnerSurveyOrderInvoiceResponse(
    Guid OrderId,
    string OrderNumber,
    string OrderStatus,
    int InvoiceRevisionNumber,
    int VerifiedBillablePoleCount,
    decimal PricePerPole,
    string Currency,
    decimal TotalAmount,
    decimal DueAmount,
    DateTimeOffset FinalizedAt,
    string? CheckoutToken = null,
    ComboInvoiceBreakdown? ComboPricing = null,
    decimal DepositCreditedAmount = 0m,
    decimal PaidAmount = 0m,
    decimal OverpaymentAmount = 0m,
    decimal MinimumTripFee = 0m,
    decimal TravelFee = 0m,
    decimal? DistanceKm = null,
    string? DistanceSource = null);
