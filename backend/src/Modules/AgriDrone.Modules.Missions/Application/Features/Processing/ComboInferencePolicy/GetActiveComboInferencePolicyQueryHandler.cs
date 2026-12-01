using AgriDrone.Modules.Missions.Domain.Processing;
using AgriDrone.Modules.Missions.Infrastructure.Persistence;
using AgriDrone.SharedKernel.Application;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class GetActiveComboInferencePolicyQueryHandler(
    MissionsDbContext dbContext)
    : IRequestHandler<GetActiveComboInferencePolicyQuery, Result<ComboInferencePolicyResponse>>
{
    public async Task<Result<ComboInferencePolicyResponse>> Handle(
        GetActiveComboInferencePolicyQuery request,
        CancellationToken cancellationToken)
    {
        var activeModels = await dbContext.AiModelVersions
            .AsNoTracking()
            .Where(model => model.IsActive && model.ModelType == AiModelType.DiseaseDetection)
            .OrderBy(model => model.CreatedAt)
            .Take(2)
            .ToListAsync(cancellationToken);

        if (activeModels.Count == 0)
        {
            return Result.Failure<ComboInferencePolicyResponse>(AppError.NotFound(
                "ComboInferencePolicy.ActiveModelNotFound",
                "No active disease detection AI model was found."));
        }

        if (activeModels.Count > 1)
        {
            return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                "ComboInferencePolicy.MultipleActiveModels",
                "Multiple active disease detection models exist; COMBO requires exactly one active model."));
        }

        var model = activeModels[0];
        var policy = ComboInferencePolicyHelper.Read(model);
        if (policy is null)
        {
            return Result.Failure<ComboInferencePolicyResponse>(AppError.Conflict(
                "ComboInferencePolicy.MissingOrInvalid",
                "Active disease detection model does not have a valid comboInferencePolicy."));
        }

        return Result.Success(ComboInferencePolicyHelper.ToResponse(model, policy));
    }
}
