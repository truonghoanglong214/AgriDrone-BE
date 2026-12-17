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
using MediatR;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgriDrone.Modules.Surveys.Application.Features.Appointments.ProposeSurveyAppointment;

internal sealed class ProposeSurveyAppointmentCommandHandler(
    ISurveyAppointmentSchedulingUnitOfWork unitOfWork,
    ISurveyAppointmentSchedulingRepository repository,
    ISurveyAppointmentSchedulingOutbox outbox,
    IAuditWriter auditWriter,
    IExecutionContext executionContext,
    TimeProvider timeProvider,
    ISurveyCustomerEmailRecipientResolver? customerEmailResolver = null)
    : IRequestHandler<ProposeSurveyAppointmentCommand,
        Result<ProposeSurveyAppointmentResponse>>
{
    public async Task<Result<ProposeSurveyAppointmentResponse>> Handle(
        ProposeSurveyAppointmentCommand command,
        CancellationToken cancellationToken)
    {
        if (!executionContext.IsInitialized ||
            executionContext.ActorId is not Guid actorId ||
            executionContext.CorrelationId == Guid.Empty)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.Forbidden());
        }

        var proposedAt = timeProvider.GetUtcNow();
        if (command.ProposedEndAt <= proposedAt ||
            command.ProposedEndAt <= command.ProposedStartAt)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.InvalidWindow());
        }

        try
        {
            return await unitOfWork.ExecuteInTransactionAsync(
                token => ProposeWithinTransactionAsync(
                    command,
                    actorId,
                    proposedAt,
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

    private async Task<Result<ProposeSurveyAppointmentResponse>>
        ProposeWithinTransactionAsync(
            ProposeSurveyAppointmentCommand command,
            Guid actorId,
            DateTimeOffset proposedAt,
            CancellationToken cancellationToken)
    {
        var stateResult = await repository.GetForManagerProposalAsync(
            command.SurveyOrderId,
            command.Purpose,
            actorId,
            proposedAt,
            cancellationToken);
        if (stateResult.IsFailure)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                stateResult.Error);
        }

        var state = stateResult.Value;
        var order = state.Order;
        try
        {
            order.EnsureVersion(command.ExpectedOrderVersion);
        }
        catch (SurveyDomainException exception)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentCommandSupport.MapDomainError(exception));
        }

        if (order.Scope != command.ExpectedScope ||
            (order.Scope == ContractScope.V3 && command.Purpose != SurveyAppointmentPurpose.Capture) ||
            (order.Scope == ContractScope.Legacy && command.Purpose == SurveyAppointmentPurpose.Capture))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyOrderError.InvalidTransition(
                    "V3 Orders require CAPTURE appointments; Legacy Orders cannot use CAPTURE appointments."));
        }

        if (command.Purpose == SurveyAppointmentPurpose.Capture &&
            order.Status != SurveyOrderStatus.AwaitingAppointment)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyOrderError.InvalidTransition(
                    "A capture appointment can only be proposed while the V3 Order awaits an appointment."));
        }

        if (command.Purpose == SurveyAppointmentPurpose.Capture &&
            state.ActiveAssignmentCurrentFlightDeadlineAt is { } flightDeadlineAt &&
            (proposedAt > flightDeadlineAt || command.ProposedEndAt > flightDeadlineAt))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                ManagerFlightDeadlineErrors.DeadlineExceeded(
                    $"Thời gian hẹn bay khảo sát vượt quá hạn hoàn thành lịch bay của Manager ({flightDeadlineAt:O}). Vui lòng gửi báo cáo xin gia hạn hạn bay với Admin."));
        }

        if (command.Purpose == SurveyAppointmentPurpose.Capture &&
            state.LatestPreflightPostponedStartAt is { } postponedStartAt &&
            TimeZoneInfo.ConvertTime(command.ProposedStartAt, SurveyAppointmentWindow.OperationsTimeZone).Date <=
                TimeZoneInfo.ConvertTime(postponedStartAt, SurveyAppointmentWindow.OperationsTimeZone).Date)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                AppError.Validation("SurveyAppointment.PreflightPostponementRequiresLaterDate",
                    "After a failed pre-flight checklist, select a date after the postponed appointment."));
        }

        if (command.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
            !order.RequiresBaselineMapping)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.BaselineMappingNotRequired());
        }

        if (command.Purpose == SurveyAppointmentPurpose.BaselineMapping &&
            order.Status != SurveyOrderStatus.AwaitingBaselineAppointment)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyOrderError.InvalidTransition(
                    "A Baseline Mapping appointment can only be proposed while the order awaits that appointment."));
        }

        if (command.Purpose == SurveyAppointmentPurpose.PaidService && !order.PostFlightSettlement &&
            (order.ConfirmedSurveyPoleCount is null ||
             order.PricePerPoleSnapshot is null ||
             order.FinalPrice is null ||
             order.Currency is null))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.PaidServiceNotReady());
        }

        if (command.Purpose == SurveyAppointmentPurpose.PaidService &&
            order.Status != SurveyOrderStatus.AwaitingPaidAppointment &&
            !(order.PostFlightSettlement && order.ServiceReviewedAt is null && order.Status == SurveyOrderStatus.AwaitingPricing))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyOrderError.InvalidTransition(
                    "A paid-service appointment can only be proposed after pole-count and pricing confirmation."));
        }

        var managerSchedulesFlight = command.Purpose == SurveyAppointmentPurpose.PaidService &&
                                     order.CanManagerSchedulePlantHealth;
        if (managerSchedulesFlight && command.ProposedStartAt <= proposedAt)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(SurveyAppointmentError.InvalidWindow());
        }

        var current = state.CurrentAppointment;
        var latest = state.LatestAppointment;
        var previousOrderStatus = order.Status;
        var previousAppointmentStatus = current?.Status;
        var managerCanTakeOverProposal = managerSchedulesFlight &&
                                         current?.Status == SurveyAppointmentStatus.Proposed;
        if (current is null &&
            (command.ExpectedCurrentAppointmentId.HasValue ||
             command.ExpectedCurrentAppointmentVersion.HasValue))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.UnexpectedCurrentAppointment());
        }

        if (current is not null &&
            current.Status != SurveyAppointmentStatus.RescheduleRequested &&
            !managerCanTakeOverProposal)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.ActiveAppointmentExists());
        }

        if (current is not null &&
            (!command.ExpectedCurrentAppointmentId.HasValue ||
             !command.ExpectedCurrentAppointmentVersion.HasValue))
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.ExpectedCurrentAppointmentRequired());
        }

        if (current is not null && current.Id != command.ExpectedCurrentAppointmentId)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentError.VersionConflict());
        }

        var reuseProposal = managerCanTakeOverProposal &&
                            current!.ProposedStartAt == command.ProposedStartAt &&
                            current.ProposedEndAt == command.ProposedEndAt;
        SurveyAppointment appointment;
        try
        {
            if (current is not null)
            {
                current.EnsureVersion(command.ExpectedCurrentAppointmentVersion!.Value);
                if (!reuseProposal)
                    current.Supersede(proposedAt);
            }

            appointment = reuseProposal ? current! : SurveyAppointment.Create(
                order.Id,
                command.Purpose,
                latest is null ? 1 : checked(latest.RevisionNumber + 1),
                latest?.Id,
                actorId,
                command.ProposedStartAt,
                command.ProposedEndAt,
                proposedAt);

            if (managerSchedulesFlight)
            {
                appointment.ConfirmBySystemManager(actorId, proposedAt);
                order.MarkPaidAppointmentConfirmed(proposedAt);
            }
        }
        catch (SurveyDomainException exception)
        {
            return Result.Failure<ProposeSurveyAppointmentResponse>(
                SurveyAppointmentCommandSupport.MapDomainError(exception));
        }

        if (!reuseProposal)
        {
            if (current is not null)
                await unitOfWork.FlushAsync(cancellationToken);
            repository.Add(appointment);
        }

        using var oldData = JsonSerializer.SerializeToDocument(new
        {
            orderStatus = previousOrderStatus.ToString(),
            previousAppointmentId = current?.Id,
            previousRevisionNumber = current?.RevisionNumber,
            previousStatus = previousAppointmentStatus?.ToString()
        });
        using var newData = JsonSerializer.SerializeToDocument(new
        {
            appointment.Id,
            appointment.RevisionNumber,
            purpose = SurveyAppointmentCommandSupport.MapPurpose(
                appointment.Purpose),
            appointment.ProposedStartAt,
            appointment.ProposedEndAt,
            appointmentStatus = appointment.Status.ToString(),
            orderStatus = order.Status.ToString(),
            appointment.ConfirmedBySystemManagerId,
            appointment.ConfirmedAt,
            systemManagerProfileId = state.SystemManagerProfileId
        });
        auditWriter.AddUserAction(
            unitOfWork,
            order.TenantId,
            order.FarmId,
            actorId,
            executionContext.CorrelationId,
            nameof(SurveyAppointment),
            appointment.Id,
            managerSchedulesFlight
                ? "SCHEDULE_PLANT_HEALTH_APPOINTMENT"
                : command.Purpose switch
                {
                    SurveyAppointmentPurpose.BaselineMapping => "PROPOSE_BASELINE_APPOINTMENT",
                    SurveyAppointmentPurpose.PaidService => "PROPOSE_PAID_SERVICE_APPOINTMENT",
                    SurveyAppointmentPurpose.Capture => "PROPOSE_CAPTURE_APPOINTMENT",
                    _ => throw new InvalidOperationException("Unsupported appointment purpose.")
                },
            oldData,
            newData,
            proposedAt);

        var envelope = IntegrationEventEnvelopeFactory.Create(
            IntegrationEventDescriptors.SurveyAppointmentChangedV1,
            Guid.CreateVersion7(),
            executionContext.CorrelationId,
            order.TenantId,
            actorId,
            proposedAt,
            SurveyAppointmentCommandSupport.CreateEvent(
                order,
                appointment,
                proposedAt));
        outbox.Add(envelope, order.Id.ToString("D"));

        if (command.Purpose == SurveyAppointmentPurpose.Capture && customerEmailResolver is not null)
        {
            var recipient = await customerEmailResolver.ResolveForOrderAsync(
                order.Id,
                unitOfWork.CurrentTransaction,
                cancellationToken);
            if (recipient is not null)
            {
                var emailId = Guid.CreateVersion7();
                var proposedEmail = new EmailNotificationRequestedV1(
                    NotificationId: emailId,
                    TemplateKey: EmailTemplateKeys.SurveyAppointmentProposed,
                    Recipients: [new EmailRecipientV1(recipient.Email, recipient.DisplayName)],
                    Variables: new Dictionary<string, string>
                    {
                        [EmailTemplateVariableKeys.ApplicantName] = recipient.DisplayName,
                        [EmailTemplateVariableKeys.OrderNumber] = recipient.OrderNumber,
                        [EmailTemplateVariableKeys.FarmName] = recipient.FarmName,
                        [EmailTemplateVariableKeys.SurveyServiceName] = recipient.ServiceName,
                        [EmailTemplateVariableKeys.AppointmentStartAt] = appointment.ProposedStartAt.ToString("O"),
                        [EmailTemplateVariableKeys.AppointmentEndAt] = appointment.ProposedEndAt.ToString("O"),
                        [EmailTemplateVariableKeys.IsFreeReflight] = "false"
                    });
                var emailEnvelope = IntegrationEventEnvelopeFactory.Create(
                    IntegrationEventDescriptors.EmailNotificationRequestedV1,
                    emailId,
                    executionContext.CorrelationId,
                    order.TenantId,
                    actorId,
                    proposedAt,
                    proposedEmail);
                outbox.Add(emailEnvelope, order.Id.ToString("D"));
            }
        }

        await unitOfWork.FlushAsync(cancellationToken);

        return Result.Success(new ProposeSurveyAppointmentResponse(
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
            proposedAt));
    }

    private static bool IsConflict(string? sqlState) => sqlState is
        PostgresErrorCodes.UniqueViolation or
        PostgresErrorCodes.SerializationFailure or
        PostgresErrorCodes.DeadlockDetected;

    private static Result<ProposeSurveyAppointmentResponse> Conflict() =>
        Result.Failure<ProposeSurveyAppointmentResponse>(
            SurveyAppointmentError.PersistenceConflict());
}
