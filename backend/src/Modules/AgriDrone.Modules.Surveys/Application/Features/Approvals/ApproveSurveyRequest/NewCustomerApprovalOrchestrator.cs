using AgriDrone.Modules.Surveys.Application.Abstractions.Approvals;
using AgriDrone.Modules.Surveys.Application.Abstractions.Queries;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Approvals.Common;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Domain;

namespace AgriDrone.Modules.Surveys.Application.Features.Approvals.ApproveSurveyRequest;

internal sealed class NewCustomerApprovalOrchestrator(
    ISurveyApprovalProvisioningPort provisioningPort,
    ISurveyApprovalNumberGenerator numberGenerator,
    ISurveyOrderRepository orderRepository,
    ISurveyApprovalReferenceQueries referenceQueries)
    : ISurveyRequestKindApprovalOrchestrator
{
    public SurveyRequestKind RequestKind => SurveyRequestKind.NewCustomer;

    public async Task<Result<SurveyApprovalOrchestrationResult>>
        OrchestrateAsync(
            SurveyRequest request,
            SurveyApprovalPrerequisites prerequisites,
            SurveyApprovalExecutionContext context,
            CancellationToken cancellationToken)
    {
        if (request.Kind != RequestKind ||
            request.TenantId.HasValue ||
            request.FarmId.HasValue ||
            request.RequestedByUserId.HasValue ||
            string.IsNullOrWhiteSpace(request.TenantName) ||
            prerequisites.TenantOwner is not null ||
            prerequisites.Farm is not null ||
            prerequisites.CurrentPrimaryAssignment is not null)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                SurveyApprovalError.RequestContextInvalid());
        }

        var emailCheck = await referenceQueries.CheckNewCustomerEmailConflictForApprovalAsync(
            request.ApplicantEmail,
            context.ApprovedAt,
            cancellationToken);
        if (emailCheck.HasActiveTenantOwner || emailCheck.HasPendingOwnerInvitation)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                SurveyApprovalError.ApplicantEmailAlreadyOwnsTenant());
        }

        var tenantCode = string.IsNullOrWhiteSpace(request.TenantCode)
            ? numberGenerator.CreateTenantCode()
            : request.TenantCode;

        var tenantResult = await provisioningPort.StageTenantAsync(
            new StageSurveyApprovalTenant(
                tenantCode,
                request.TenantName ?? request.ApplicantName,
                context.ApprovedAt),
            cancellationToken);
        if (tenantResult.IsFailure)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                tenantResult.Error);
        }

        if (string.IsNullOrWhiteSpace(request.TenantCode))
        {
            request.AssignProvisionedTenantCode(tenantResult.Value.Code, context.ApprovedAt);
        }

        var farmResult = await provisioningPort.StageFarmAsync(
            new StageSurveyApprovalFarm(
                tenantResult.Value.TenantId,
                context.ActorId,
                numberGenerator.CreateFarmCode(),
                request.FarmName,
                request.FarmAddress,
                request.ApproximateAreaHa,
                request.MapLocation.X,
                request.MapLocation.Y,
                request.MapLocation.SRID,
                context.ApprovedAt),
            cancellationToken);
        if (farmResult.IsFailure)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                farmResult.Error);
        }

        SurveyOrder order;
        if (request.SurveyService.Scope == ContractScope.V3)
        {
            if (context.CommercialSnapshot is null)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    SurveyApprovalError.CommercialPolicyMismatch("Commercial snapshot is required for V3 survey order."));
            }

            order = SurveyOrder.CreateV3CaptureOrder(
                numberGenerator.CreateOrderNumber(),
                tenantResult.Value.TenantId,
                farmResult.Value.FarmId,
                request.Id,
                request.SurveyServiceId,
                context.CommercialSnapshot,
                requiresBaselineMapping: true,
                previousCompatibleOrderId: prerequisites.OrderCompatibility.PreviousCompatibleOrderId,
                previousOrderCompatibilityPolicyVersion: prerequisites.OrderCompatibility.PolicyVersion,
                previousOrderCompatibilityReason: prerequisites.OrderCompatibility.Reason,
                createdAt: context.ApprovedAt);

            if (prerequisites.FlightDeadlinePlan is not { } deadlinePlan)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    ManagerFlightDeadlineErrors.PolicyNotConfigured());
            }

            var busyResult = await provisioningPort.MarkManagerBusyAsync(
                prerequisites.Manager.SystemManagerProfileId,
                context.ApprovedAt,
                cancellationToken);
            if (busyResult.IsFailure)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(busyResult.Error);
            }

            var orderManagerAssignment = SurveyOrderManagerAssignment.CreateAssigned(
                Guid.CreateVersion7(),
                order.Id,
                order.TenantId,
                order.FarmId,
                prerequisites.Manager.SystemManagerProfileId,
                context.ActorId,
                Guid.CreateVersion7(),
                CreateAssignmentReason(request.RequestNumber),
                context.ApprovedAt,
                deadlinePlan.PolicyVersionId,
                deadlinePlan.FlightDeadlineDays,
                deadlinePlan.InitialFlightDeadlineAt,
                deadlinePlan.DeadlineLocalDate,
                deadlinePlan.DeadlineTimeZoneId);
            order.AssignManager(prerequisites.Manager.SystemManagerProfileId, orderManagerAssignment.Id);
            orderRepository.Add(order);
            orderRepository.AddManagerAssignment(orderManagerAssignment);

            var commercialSnapshot = SurveyOrderCommercialSnapshot.Create(
                order.Id,
                context.CommercialSnapshot,
                context.ApprovedAt);
            orderRepository.AddCommercialSnapshot(commercialSnapshot);

            var depositObligation = SurveyDepositObligation.Create(
                Guid.CreateVersion7(),
                order.Id,
                order.TenantId,
                order.FarmId,
                context.CommercialSnapshot.BusinessPolicyVersionId,
                context.CommercialSnapshot.DepositPolicyId,
                context.CommercialSnapshot.DepositAmount,
                context.CommercialSnapshot.Currency,
                context.ApprovedAt);
            order.BindDepositObligation(depositObligation.Id);
            orderRepository.AddDepositObligation(depositObligation);

            var initialHistory = OrderStateHistory.CreateInitial(
                Guid.NewGuid(),
                order.Id,
                order.Version,
                order.Status,
                context.ActorId,
                "APPROVAL",
                $"Survey order created by approval of survey request {request.RequestNumber}.",
                context.CorrelationId,
                context.ApprovedAt);
            orderRepository.AddStateHistory(initialHistory);
        }
        else
        {
            order = SurveyOrder.Create(
                numberGenerator.CreateOrderNumber(),
                tenantResult.Value.TenantId,
                farmResult.Value.FarmId,
                request.Id,
                request.SurveyServiceId,
                requiresBaselineMapping: true,
                prerequisites.OrderCompatibility.PreviousCompatibleOrderId,
                prerequisites.OrderCompatibility.PolicyVersion,
                prerequisites.OrderCompatibility.Reason,
                context.ApprovedAt,
                prerequisites.ApplicableDepositAmount,
                prerequisites.ApplicableComboDiscountPercentage);
            order.EnablePostFlightSettlement(prerequisites.Service.ServiceType!.Value,
                prerequisites.Service.PriceId!.Value, prerequisites.Service.PricePerPole!.Value,
                prerequisites.Service.MappingPricePerPole, prerequisites.Service.PlantHealthPricePerPole);
            orderRepository.Add(order);
        }

        var assignmentResult = await provisioningPort
            .StagePrimaryManagerAssignmentAsync(
                new StageSurveyApprovalPrimaryAssignment(
                    tenantResult.Value.TenantId,
                    farmResult.Value.FarmId,
                    prerequisites.Manager.SystemManagerProfileId,
                    context.ActorId,
                    CreateAssignmentReason(request.RequestNumber),
                    context.ApprovedAt),
                cancellationToken);
        if (assignmentResult.IsFailure)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                assignmentResult.Error);
        }

        var presetPhone = PhoneNumberNormalizer.TryNormalize(
            request.ApplicantPhone,
            out var normalizedPresetPhone)
            ? normalizedPresetPhone
            : null;

        var invitationResult = await provisioningPort.StageOwnerInvitationAsync(
            new StageSurveyApprovalOwnerInvitation(
                tenantResult.Value.TenantId,
                context.ActorId,
                request.ApplicantEmail,
                context.ApprovedAt,
                request.ApplicantName,
                presetPhone),
            cancellationToken);
        if (invitationResult.IsFailure)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                invitationResult.Error);
        }

        return Result.Success(new SurveyApprovalOrchestrationResult(
            order,
            tenantResult.Value.TenantId,
            farmResult.Value.FarmId,
            prerequisites.Manager.SystemManagerProfileId,
            assignmentResult.Value.AssignmentId,
            invitationResult.Value.InvitationId));
    }

    private static string CreateAssignmentReason(string requestNumber) =>
        $"Primary assignment created by approval of survey request {requestNumber}.";
}
