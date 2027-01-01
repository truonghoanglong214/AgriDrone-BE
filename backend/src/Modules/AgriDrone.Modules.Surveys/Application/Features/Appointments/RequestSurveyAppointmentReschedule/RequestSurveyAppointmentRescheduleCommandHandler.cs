using System.Text.Json;
using AgriDrone.IntegrationContracts.Messaging;
using AgriDrone.Modules.Surveys.Application.Abstractions.Appointments;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Appointments.Common;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedInfrastructure.Auditing;
using AgriDrone.SharedInfrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Modules.Surveys.Application.Features.Appointments.RequestSurveyAppointmentReschedule;

internal sealed class RequestSurveyAppointmentRescheduleCommandHandler(
    ISurveyAppointmentSchedulingUnitOfWork unitOfWork,
    ISurveyAppointmentSchedulingRepository repository,
    ISurveyAppointmentSchedulingOutbox outbox,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    TimeProvider timeProvider)
    : IRequestHandler<RequestSurveyAppointmentRescheduleCommand,
        Result<RequestSurveyAppointmentRescheduleResponse>>
{
    public async Task<Result<RequestSurveyAppointmentRescheduleResponse>> Handle(
        RequestSurveyAppointmentRescheduleCommand command,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized ||
            executionContext.ActorId is not Guid actorId ||
            executionContext.CorrelationId == Guid.Empty)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                SurveyAppointmentError.Forbidden());
        }

        var requestedAt = timeProvider.GetUtcNow();
        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                token => RequestWithinTransactionAsync(
                    command,
                    actorId,
                    requestedAt,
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

    private async Task<Result<RequestSurveyAppointmentRescheduleResponse>>
        RequestWithinTransactionAsync(
            RequestSurveyAppointmentRescheduleCommand command,
            Guid actorId,
            DateTimeOffset requestedAt,
            CancellationToken cancellationToken)
    {
        var stateResult = await repository.GetForOwnerMutationAsync(
            command.SurveyOrderId,
            command.AppointmentId,
            actorId,
            cancellationToken);
        if (stateResult.IsFailure)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                stateResult.Error);
        }

        var order = stateResult.Value.Order;
        var appointment = stateResult.Value.Appointment;
        if (order.Scope != command.ExpectedScope ||
            (order.Scope == ContractScope.V3 && appointment.Purpose != SurveyAppointmentPurpose.Capture) ||
            (order.Scope == ContractScope.Legacy && appointment.Purpose == SurveyAppointmentPurpose.Capture))
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                SurveyOrderError.InvalidTransition(
                    "Appointment purpose does not match the Order contract scope."));
        }
        if (appointment.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
            !order.RequiresBaselineMapping)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                SurveyAppointmentError.BaselineMappingNotRequired());
        }

        if (appointment.Purpose == SurveyAppointmentPurpose.PaidService &&
            stateResult.Value.HasActivePayment)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                SurveyAppointmentError.ActivePaymentBlocksReschedule());
        }

        if (appointment.Purpose == SurveyAppointmentPurpose.Capture &&
            stateResult.Value.HasActiveCaptureAttempt)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                SurveyOrderError.InvalidTransition(
                    "A capture appointment cannot be rescheduled after an active CaptureAttempt has been prepared."));
        }

        var previousAppointmentStatus = appointment.Status;
        var previousOrderStatus = order.Status;
        try
        {
            order.EnsureVersion(command.ExpectedOrderVersion);
            appointment.EnsureVersion(command.ExpectedAppointmentVersion);
            appointment.RequestReschedule(command.Reason, requestedAt);
            if (appointment.Purpose == SurveyAppointmentPurpose.Capture)
            {
                stateResult.Value.ActiveAssignment?.ClearFutureFlightDeadline(requestedAt);
            }

            if (appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                previousOrderStatus is SurveyOrderStatus.AwaitingDeposit or SurveyOrderStatus.ReadyForCapture)
            {
                order.TransitionToAwaitingAppointmentV3(requestedAt);
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.Capture &&
                     previousOrderStatus != SurveyOrderStatus.AwaitingAppointment)
            {
                return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                    SurveyOrderError.InvalidTransition(
                        "A capture appointment cannot be rescheduled after capture execution started."));
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
                previousOrderStatus is
                    SurveyOrderStatus.AwaitingBoundaryCapture or
                    SurveyOrderStatus.AwaitingBaselineDeposit or
                    SurveyOrderStatus.BaselineReady)
            {
                order.ReopenBaselineAppointment(requestedAt);
                await repository.InvalidateBaselineFieldWorkflowAsync(
                    order.Id,
                    cancellationToken);
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
                     previousOrderStatus !=
                     SurveyOrderStatus.AwaitingBaselineAppointment)
            {
                return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                    SurveyOrderError.InvalidTransition(
                        "A Baseline Mapping appointment cannot be rescheduled after Baseline work started."));
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.PaidService &&
                     (previousOrderStatus == SurveyOrderStatus.AwaitingPayment ||
                     (order.PostFlightSettlement && previousOrderStatus is SurveyOrderStatus.ReadyForPaidService or SurveyOrderStatus.AwaitingBaselineDeposit)))
            {
                order.ReopenPaidAppointment(requestedAt);
            }
            else if (appointment.Purpose == SurveyAppointmentPurpose.PaidService &&
                     previousOrderStatus != SurveyOrderStatus.AwaitingPaidAppointment)
            {
                return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
                    SurveyOrderError.InvalidTransition(
                        "A paid-service appointment cannot be rescheduled after paid-service readiness opened."));
            }
        }
        catch (SurveyDomainException exception)
        {
            return Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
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
            reason = appointment.RescheduleReason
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
                SurveyAppointmentPurpose.BaselineMapping => "REQUEST_BASELINE_APPOINTMENT_RESCHEDULE",
                SurveyAppointmentPurpose.PaidService => "REQUEST_PAID_SERVICE_APPOINTMENT_RESCHEDULE",
                SurveyAppointmentPurpose.Capture => "REQUEST_CAPTURE_APPOINTMENT_RESCHEDULE",
                _ => throw new InvalidOperationException("Unsupported appointment purpose.")
            },
            oldData,
            newData,
            requestedAt);

        var envelope = IntegrationEventEnvelopeFactory.Create(
            IntegrationEventDescriptors.SurveyAppointmentChangedV1,
            Guid.CreateVersion7(),
            executionContext.CorrelationId,
            order.TenantId,
            actorId,
            requestedAt,
            SurveyAppointmentCommandSupport.CreateEvent(
                order,
                appointment,
                requestedAt));
        outbox.Add(envelope, order.Id.ToString("D"));
        await unitOfWork.FlushAsync(cancellationToken);

        return Result.Success(new RequestSurveyAppointmentRescheduleResponse(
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
            appointment.RescheduleReason!,
            requestedAt));
    }

    private static bool IsConflict(string? sqlState) => sqlState is
        PostgresErrorCodes.UniqueViolation or
        PostgresErrorCodes.SerializationFailure or
        PostgresErrorCodes.DeadlockDetected;

    private static Result<RequestSurveyAppointmentRescheduleResponse>
        Conflict() =>
        Result.Failure<RequestSurveyAppointmentRescheduleResponse>(
            SurveyAppointmentError.PersistenceConflict());
}
