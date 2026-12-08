using AgriDrone.Api.Contracts.Surveys.Payments;
using AgriDrone.Modules.Surveys.Application.Features.Payments.GetSurveyPaymentHistory;
using AgriDrone.Modules.Surveys.Application.Features.Payments.InitiateSurveyPayment;

namespace AgriDrone.Api.Mapping;

internal static class SurveyPaymentResponseMapper
{
    public static SurveyPaymentHistoryApiResponse ToResponse(
        SurveyPaymentHistoryResponse response) => new(
            response.SurveyOrderId,
            response.Payments.Select(payment => new SurveyPaymentHistoryItemApiResponse(
                payment.SurveyPaymentId,
                payment.Purpose,
                payment.Amount,
                payment.Currency,
                payment.Provider,
                payment.ProviderReference,
                payment.Status,
                payment.CreatedAt,
                payment.UpdatedAt,
                payment.ConfirmedAt,
                payment.PaymentVersion,
                payment.Events.Select(paymentEvent =>
                    new SurveyPaymentHistoryEventApiResponse(
                        paymentEvent.EventType,
                        paymentEvent.OccurredAt,
                        paymentEvent.ReceivedAt)).ToArray()))
                .ToArray());

    public static InitiateSurveyPaymentApiResponse ToResponse(
        InitiateSurveyPaymentResponse response) => new(
            response.SurveyPaymentId,
            response.SurveyOrderId,
            response.PaidServiceAppointmentId,
            response.Amount,
            response.Currency,
            response.Provider,
            response.ProviderReference,
            response.PaymentStatus,
            response.RedirectUrl,
            response.ClientToken,
            response.ExpiresAt,
            response.PaymentVersion,
            response.OrderVersion,
            response.InitiatedAt,
            response.AppointmentId ?? response.PaidServiceAppointmentId);
}
