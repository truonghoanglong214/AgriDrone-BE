using System.Text.Json;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Surveys.Application.Abstractions.Appointments;
using AgriDrone.Modules.Surveys.Application.Abstractions.Notifications;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Appointments.Common;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Modules.Surveys.Application.Features.Appointments.ConfirmSurveyAppointment;

internal sealed class ConfirmSurveyAppointmentCommandHandler(
    ISurveyAppointmentSchedulingUnitOfWork unitOfWork,
    ISurveyAppointmentSchedulingRepository repository,
    ISurveyAppointmentSchedulingOutbox outbox,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    ISurveyCustomerEmailRecipientResolver? customerEmailResolver = null)
    : IRequestHandler<ConfirmSurveyAppointmentCommand,
        Result<ConfirmSurveyAppointmentResponse>>
{
    public async Task<Result<ConfirmSurveyAppointmentResponse>> Handle(
        ConfirmSurveyAppointmentCommand command,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized ||
            executionContext.ActorId is not Guid actorId ||
            executionContext.CorrelationId == Guid.Empty)
        {
            return Result.Failure<ConfirmSurveyAppointmentResponse>(
                SurveyAppointmentError.Forbidden());
        }

        var confirmedAt = timeProvider.GetUtcNow();
        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                token => ConfirmWithinTransactionAsync(
                    command,
                    actorId,
                    confirmedAt,
                    token),
                cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
        catch (PostgresException exception) when (IsConflict(exception.SqlState))
        {
            return Conflict();
        }
        catch (DbUpdateException exception) when (
            exception.HasPostgresSqlState(PostgresErrorCodes.UniqueViolation) ||
            exception.HasPostgresSqlState(PostgresErrorCodes.SerializationFailure) ||
            exception.HasPostgresSqlState(PostgresErrorCodes.DeadlockDetected))
        {
            return Conflict();
        }
    }

    private async Task<Result<ConfirmSurveyAppointmentResponse>>
        ConfirmWithinTransactionAsync(
            ConfirmSurveyAppointmentCommand command,
            Guid actorId,
            DateTimeOffset confirmedAt,
            CancellationToken cancellationToken)
    {
        var stateResult = await repository.GetForOwnerMutationAsync(
            command.SurveyOrderId,
            command.AppointmentId,
            actorId,
            cancellationToken);
        if (stateResult.IsFailure)
        {
            return Result.Failure<ConfirmSurveyAppointmentResponse>(
                stateResult.Error);
        }

        var order = stateResult.Value.Order;
        var appointment = stateResult.Value.Appointment;
        if (order.Scope != command.ExpectedScope ||
            (order.Scope == ContractScope.V3 && appointment.Purpose != SurveyAppointmentPurpose.Capture) ||
            (order.Scope == ContractScope.Legacy && appointment.Purpose == SurveyAppointmentPurpose.Capture))
        {
            return Result.Failure<ConfirmSurveyAppointmentResponse>(
                SurveyOrderError.InvalidTransition(
                    "Appointment purpose does not match the Order contract scope."));
        }
        if (appointment.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
            !order.RequiresBaselineMapping)
        {
            return Result.Failure<ConfirmSurveyAppointmentResponse>(
                SurveyAppointmentError.BaselineMappingNotRequired());
        }

        var previousAppointmentStatus = appointment.Status;
        var previousOrderStatus = order.Status;
        try
        {
            order.EnsureVersion(command.ExpectedOrderVersion);
            appointment.EnsureVersion(command.ExpectedAppointmentVersion);
            appointment.Confirm(actorId, confirmedAt);
            if (appointment.Purpose == SurveyAppointmentPurpose.Capture)
            {
                if (!order.DepositObligationId.HasValue)
                {
                    return Result.Failure<ConfirmSurveyAppointmentResponse>(
                        SurveyOrderError.InvalidTransition(
                            "The V3 Order has no pinned deposit obligation."));
                }

                if (stateResult.Value.DepositSatisfied)
                {
                    order.TransitionToReadyForCaptureV3(confirmedAt);
                }
                else
                {
                    order.TransitionToAwaitingDepositV3(confirmedAt);
                }

                order.RecordOwnerConfirmedCaptureStart(appointment.ProposedStartAt);
                stateResult.Value.ActiveAssignment?.ScheduleFlightDeadline(
                    appointment.ProposedStartAt, confirmedAt);
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.BaselineMapping)
            {
                order.MarkBaselineAppointmentConfirmed(confirmedAt);
            }
            else
            {
                order.MarkPaidAppointmentConfirmed(confirmedAt);
            }
        }
        catch (SurveyDomainException exception)
        {
            return Result.Failure<ConfirmSurveyAppointmentResponse>(
                SurveyAppointmentCommandSupport.MapDomainError(exception));
        }

        using var oldData = JsonSerializer.SerializeToDocument(new
        {
            appointmentStatus = previousAppointmentStatus.ToString(),
            orderStatus = previousOrderStatus.ToString()
        });
        using var newData = JsonSerializer.SerializeToDocument(new
        {
            appointmentStatus = appointment.Status.ToString(),
            orderStatus = order.Status.ToString(),
            appointment.ConfirmedAt
        });
        auditWriter.AddUserAction(
            unitOfWork,
            order.TenantId,
            order.FarmId,
            actorId,
            executionContext.CorrelationId,
            nameof(SurveyAppointment),
            appointment.Id,
            appointment.Purpose switch
            {
                SurveyAppointmentPurpose.BaselineMapping => "CONFIRM_BASELINE_APPOINTMENT",
                SurveyAppointmentPurpose.PaidService => "CONFIRM_PAID_SERVICE_APPOINTMENT",
                SurveyAppointmentPurpose.Capture => "CONFIRM_CAPTURE_APPOINTMENT",
                _ => throw new InvalidOperationException("Unsupported appointment purpose.")
            },
            oldData,
            newData,
            confirmedAt);

        var envelope = IntegrationEventEnvelopeFactory.Create(
            IntegrationEventDescriptors.SurveyAppointmentChangedV1,
            Guid.CreateVersion7(),
            executionContext.CorrelationId,
            order.TenantId,
            actorId,
            confirmedAt,
            SurveyAppointmentCommandSupport.CreateEvent(
                order,
                appointment,
                confirmedAt));
        outbox.Add(envelope, order.Id.ToString("D"));

        if (appointment.Purpose == SurveyAppointmentPurpose.Capture && customerEmailResolver is not null)
        {
            var recipient = await customerEmailResolver.ResolveForOrderAsync(
                order.Id,
                unitOfWork.CurrentTransaction,
                cancellationToken);
            if (recipient is not null)
            {
                var emailId = Guid.CreateVersion7();
                var updateEventType = order.Status == SurveyOrderStatus.AwaitingDeposit
                    ? "CONFIRMED_AWAITING_DEPOSIT"
                    : "CONFIRMED_READY";
                var updatedEmail = new EmailNotificationRequestedV1(
                    NotificationId: emailId,
                    TemplateKey: EmailTemplateKeys.SurveyAppointmentUpdated,
                    Recipients: [new EmailRecipientV1(recipient.Email, recipient.DisplayName)],
                    Variables: new Dictionary<string, string>
                    {
                        [EmailTemplateVariableKeys.ApplicantName] = recipient.DisplayName,
                        [EmailTemplateVariableKeys.OrderNumber] = recipient.OrderNumber,
                        [EmailTemplateVariableKeys.FarmName] = recipient.FarmName,
                        [EmailTemplateVariableKeys.SurveyServiceName] = recipient.ServiceName,
                        [EmailTemplateVariableKeys.UpdateEventType] = updateEventType,
                        [EmailTemplateVariableKeys.StatusLabel] =
                            VietnameseEmailFormatting.FormatSurveyOrderStatus(order.Status.ToString()),
                        [EmailTemplateVariableKeys.AppointmentStartAt] = appointment.ProposedStartAt.ToString("O"),
                        [EmailTemplateVariableKeys.AppointmentEndAt] = appointment.ProposedEndAt.ToString("O"),
                        [EmailTemplateVariableKeys.OccurredAt] = confirmedAt.ToString("O")
                    });
                var emailEnvelope = IntegrationEventEnvelopeFactory.Create(
                    IntegrationEventDescriptors.EmailNotificationRequestedV1,
                    emailId,
                    executionContext.CorrelationId,
                    order.TenantId,
                    actorId,
                    confirmedAt,
                    updatedEmail);
                outbox.Add(emailEnvelope, order.Id.ToString("D"));
            }
        }

        await unitOfWork.FlushAsync(cancellationToken);

        return Result.Success(new ConfirmSurveyAppointmentResponse(
            order.Id,
            appointment.Id,
            appointment.Purpose,
            appointment.RevisionNumber,
            appointment.PreviousAppointmentId,
            appointment.ProposedStartAt,
            appointment.ProposedEndAt,
            appointment.Status,
            appointment.Version,
            order.Status,
            order.Version,
            actorId,
            confirmedAt));
    }

    private static bool IsConflict(string? sqlState) => sqlState is
        PostgresErrorCodes.UniqueViolation or
        PostgresErrorCodes.SerializationFailure or
        PostgresErrorCodes.DeadlockDetected;

    private static Result<ConfirmSurveyAppointmentResponse> Conflict() =>
        Result.Failure<ConfirmSurveyAppointmentResponse>(
            SurveyAppointmentError.PersistenceConflict());
}
