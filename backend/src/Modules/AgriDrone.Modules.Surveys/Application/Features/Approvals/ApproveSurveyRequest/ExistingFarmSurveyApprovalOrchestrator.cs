using AgriDrone.Modules.Surveys.Application.Abstractions.Approvals;
using AgriDrone.Modules.Surveys.Application.Errors;
using AgriDrone.Modules.Surveys.Application.Features.Approvals.Common;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Surveys.Application.Features.Approvals.ApproveSurveyRequest;

internal sealed class ExistingFarmSurveyApprovalOrchestrator(
    ISurveyApprovalNumberGenerator numberGenerator,
    ISurveyOrderRepository orderRepository,
    ISurveyApprovalProvisioningPort? provisioningPort = null)
    : ISurveyRequestKindApprovalOrchestrator
{
    public SurveyRequestKind RequestKind => SurveyRequestKind.ExistingFarmSurvey;

    public async Task<Result<SurveyApprovalOrchestrationResult>> OrchestrateAsync(
        SurveyRequest request,
        SurveyApprovalPrerequisites prerequisites,
        SurveyApprovalExecutionContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Kind != RequestKind ||
            request.TenantId is not Guid tenantId ||
            request.FarmId is not Guid farmId ||
            request.RequestedByUserId is not Guid requestedByUserId ||
            prerequisites.TenantOwner is not { } owner ||
            owner.TenantId != tenantId ||
            owner.UserId != requestedByUserId ||
            prerequisites.Farm is not { } farm ||
            farm.TenantId != tenantId ||
            farm.FarmId != farmId ||
            prerequisites.CurrentPrimaryAssignment is not { } assignment ||
            assignment.TenantId != tenantId ||
            assignment.FarmId != farmId)
        {
            return Result.Failure<SurveyApprovalOrchestrationResult>(
                SurveyApprovalError.RequestContextInvalid());
        }

        var managerId = prerequisites.Manager.SystemManagerProfileId;
        Guid? primaryAssignmentId = assignment.SystemManagerProfileId == managerId ? assignment.AssignmentId : null;
        SurveyOrder order;
        if (request.SurveyService.Scope == ContractScope.V3)
        {
            if (prerequisites.FarmBaseline is null ||
                !prerequisites.FarmBaseline.CurrentPublishedBaseMapVersionId.HasValue ||
                prerequisites.RequiresBaselineMapping)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    SurveyApprovalError.RequestContextInvalid());
            }
            if (context.CommercialSnapshot is null)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    SurveyApprovalError.CommercialPolicyMismatch("Commercial snapshot is required for V3 survey order."));
            }

            order = SurveyOrder.CreateV3CaptureOrder(
                numberGenerator.CreateOrderNumber(),
                tenantId,
                farmId,
                request.Id,
                request.SurveyServiceId,
                context.CommercialSnapshot,
                requiresBaselineMapping: false,
                farmBaseMapVersionId: prerequisites.FarmBaseline.CurrentPublishedBaseMapVersionId.Value,
                previousCompatibleOrderId: prerequisites.OrderCompatibility.PreviousCompatibleOrderId,
                previousOrderCompatibilityPolicyVersion: prerequisites.OrderCompatibility.PolicyVersion,
                previousOrderCompatibilityReason: prerequisites.OrderCompatibility.Reason,
                createdAt: context.ApprovedAt);
            var baselineId = prerequisites.FarmBaseline.V3BaselineMapVersionId ??
                prerequisites.FarmBaseline.CurrentPublishedBaseMapVersionId.Value;
            order.SetBaselineMapVersion(baselineId, order.Version, context.ApprovedAt);
            if (prerequisites.FarmBaseline.FarmBoundaryVersionId is Guid boundaryId &&
                boundaryId != Guid.Empty)
            {
                order.PinFollowUpFarmBoundary(boundaryId, context.ActorId, context.ApprovedAt);
            }
            if (prerequisites.FlightDeadlinePlan is not { } deadlinePlan)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    ManagerFlightDeadlineErrors.PolicyNotConfigured());
            }

            if (provisioningPort is not null)
            {
                var busyResult = await provisioningPort.MarkManagerBusyAsync(
                    managerId,
                    context.ApprovedAt,
                    cancellationToken);
                if (busyResult.IsFailure)
                {
                    return Result.Failure<SurveyApprovalOrchestrationResult>(busyResult.Error);
                }
            }

            var orderManagerAssignment = SurveyOrderManagerAssignment.CreateAssigned(
                Guid.CreateVersion7(),
                order.Id,
                order.TenantId,
                order.FarmId,
                managerId,
                context.ActorId,
                Guid.CreateVersion7(),
                $"Assigned upon approval of survey request {request.RequestNumber}.",
                context.ApprovedAt,
                deadlinePlan.PolicyVersionId,
                deadlinePlan.FlightDeadlineDays,
                deadlinePlan.InitialFlightDeadlineAt,
                deadlinePlan.DeadlineLocalDate,
                deadlinePlan.DeadlineTimeZoneId);
            order.AssignManager(managerId, orderManagerAssignment.Id);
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
            if (primaryAssignmentId is null)
            {
                return Result.Failure<SurveyApprovalOrchestrationResult>(
                    SurveyApprovalError.RequestContextInvalid());
            }

            order = SurveyOrder.Create(
                numberGenerator.CreateOrderNumber(),
                tenantId,
                farmId,
                request.Id,
                request.SurveyServiceId,
                prerequisites.RequiresBaselineMapping,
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

        return Result.Success(
            new SurveyApprovalOrchestrationResult(
                order,
                tenantId,
                farmId,
                managerId,
                primaryAssignmentId,
                OwnerInvitationId: null));
    }
}
