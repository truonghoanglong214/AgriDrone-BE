using FluentValidation;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.ManagerFlightDeadlinePolicies;

internal sealed class PublishManagerFlightDeadlinePolicyCommandValidator
    : AbstractValidator<PublishManagerFlightDeadlinePolicyCommand>
{
    public PublishManagerFlightDeadlinePolicyCommandValidator()
    {
        RuleFor(x => x.MinAllowedDeadlineDays).InclusiveBetween(1, 90);
        RuleFor(x => x.MaxAllowedDeadlineDays)
            .InclusiveBetween(1, 180)
            .GreaterThanOrEqualTo(x => x.MinAllowedDeadlineDays);
        RuleFor(x => x.DefaultDeadlineDays)
            .InclusiveBetween(1, 90)
            .Must((cmd, days) => days >= cmd.MinAllowedDeadlineDays && days <= cmd.MaxAllowedDeadlineDays)
            .WithMessage("DefaultDeadlineDays must fall within [MinAllowedDeadlineDays, MaxAllowedDeadlineDays].");
        RuleFor(x => x.TimeZoneId).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ExpectedLatestVersion)
            .GreaterThanOrEqualTo(0)
            .When(x => x.ExpectedLatestVersion.HasValue);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500);
    }
}
