using AgriDrone.Modules.Farms.Application.Abstractions.Maps;
using AgriDrone.Modules.Farms.Application.Errors;
using AgriDrone.Modules.Farms.Application.Services;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using MediatR;

namespace AgriDrone.Modules.Farms.Application.Features.Maps.ValidateFarmBaseMapDraft;

internal sealed class ValidateFarmBaseMapDraftQueryHandler(
    IFarmBaseMapQueries mapQueries,
    ISystemManagerAccessService managerAccessService,
    IExecutionContext executionContext,
    IBaselineMappingBatchValidator validator)
    : IRequestHandler<ValidateFarmBaseMapDraftQuery, Result<BaselineMappingBatchValidationResult>>
{
    public async Task<Result<BaselineMappingBatchValidationResult>> Handle(
        ValidateFarmBaseMapDraftQuery query,
        CancellationToken cancellationToken)
    {
        if (executionContext.ActorId is not Guid)
        {
            return Result.Failure<BaselineMappingBatchValidationResult>(
                AuthenticationError.CurrentUserRequired());
        }

        var access = await managerAccessService.ResolveFarmAccessAsync(
            query.FarmId,
            cancellationToken);

        if (!access.IsAllowed)
        {
            return Result.Failure<BaselineMappingBatchValidationResult>(FarmError.NotFound());
        }

        var batch = await mapQueries.FindValidationBatchAsync(query.FarmId, query.DraftId, cancellationToken);

        if (batch is null)
        {
            return Result.Failure<BaselineMappingBatchValidationResult>(
                AppError.NotFound("MappingCandidateBatch.NotFound", "Mapping candidate batch not found."));
        }

        var boundary = await mapQueries.FindBoundaryAsync(batch.FarmBoundaryVersionId, cancellationToken);

        var validationResult = validator.Validate(batch, boundary);

        return Result.Success(validationResult);
    }
}
