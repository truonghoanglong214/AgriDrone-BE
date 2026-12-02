using AgriDrone.Modules.Missions.Application.Abstractions.Processing;
using AgriDrone.SharedKernel.Application;
using MediatR;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class GetActiveComboInferencePolicyQueryHandler(
    IComboInferencePolicyQueries policyQueries)
    : IRequestHandler<GetActiveComboInferencePolicyQuery, Result<ComboInferencePolicyResponse>>
{
    public async Task<Result<ComboInferencePolicyResponse>> Handle(
        GetActiveComboInferencePolicyQuery request,
        CancellationToken cancellationToken)
    {
        var activeModels = await policyQueries.ListActiveDiseaseDetectionModelsAsync(cancellationToken);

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
