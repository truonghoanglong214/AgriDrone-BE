using FluentValidation;

namespace AgriDrone.Modules.Missions.Application.Features.Processing;

internal sealed class UpdateComboInferencePolicyCommandValidator
    : AbstractValidator<UpdateComboInferencePolicyCommand>
{
    public UpdateComboInferencePolicyCommandValidator()
    {
        RuleFor(c => c.PolicyVersion)
            .NotEmpty()
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .WithMessage("PolicyVersion is required.")
            .Must(v => v is null || v.Trim().Length <= 128)
            .WithMessage("PolicyVersion must not exceed 128 characters.");

        RuleFor(c => c.Confidence)
            .Must(v => double.IsFinite(v) && v is >= 0 and <= 1)
            .WithMessage("Confidence must be between 0 and 1.");

        RuleFor(c => c.ClusterRadiusMeters)
            .Must(v => double.IsFinite(v) && v is > 0 and <= 1000)
            .WithMessage("ClusterRadiusMeters must be greater than 0 and at most 1000.");

        RuleFor(c => c.BufferMeters)
            .Must(v => double.IsFinite(v) && v is > 0 and <= 1000)
            .WithMessage("BufferMeters must be greater than 0 and at most 1000.");

        RuleFor(c => c.MinClusterTrees)
            .InclusiveBetween(1, 1000)
            .WithMessage("MinClusterTrees must be between 1 and 1000.");

        RuleFor(c => c.BoundaryReviewThresholdMeters)
            .Must(v => !v.HasValue || (double.IsFinite(v.Value) && v.Value is > 0 and <= 1000))
            .WithMessage("BoundaryReviewThresholdMeters must be greater than 0 and at most 1000.");

        RuleFor(c => c.MaxSnapDistanceMeters)
            .Must(v => !v.HasValue || (double.IsFinite(v.Value) && v.Value is > 0 and <= 1000))
            .WithMessage("MaxSnapDistanceMeters must be greater than 0 and at most 1000.");

        RuleFor(c => c.MatchingToleranceMeters)
            .Must(v => !v.HasValue || (double.IsFinite(v.Value) && v.Value is > 0 and <= 1000))
            .WithMessage("MatchingToleranceMeters must be greater than 0 and at most 1000.");
    }
}
