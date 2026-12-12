using FluentValidation;

namespace AgriDrone.Modules.Surveys.Application.Features.Policies.FieldCheckinPolicies;

internal sealed class PublishFieldCheckinPolicyCommandValidator
    : AbstractValidator<PublishFieldCheckinPolicyCommand>
{
    public PublishFieldCheckinPolicyCommandValidator()
    {
        RuleFor(x => x.ChallengeTtlSeconds).InclusiveBetween(60, 1800);
        RuleFor(x => x.ChallengeReuseMinRemainingSeconds)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(x => x.ChallengeTtlSeconds);
        RuleFor(x => x.MaxCaptureAgeSeconds).InclusiveBetween(30, 1800);
        RuleFor(x => x.MaxFutureSkewSeconds).InclusiveBetween(0, 300);
        RuleFor(x => x.MaxGpsAccuracyMeters)
            .Must(v => !double.IsNaN(v) && !double.IsInfinity(v))
            .WithMessage("MaxGpsAccuracyMeters must be a finite number.")
            .InclusiveBetween(5.0, 1000.0);
        RuleFor(x => x.FarmBufferMeters)
            .Must(v => !double.IsNaN(v) && !double.IsInfinity(v))
            .WithMessage("FarmBufferMeters must be a finite number.")
            .InclusiveBetween(10.0, 5000.0);
        RuleFor(x => x.OutOfRangeMode).IsInEnum();
        RuleFor(x => x.MaxEvidencesPerStagePerAttempt).InclusiveBetween(1, 20);
        RuleFor(x => x.MaxFileSizeBytes).InclusiveBetween(524_288, 10_485_760);
        RuleFor(x => x.ExpectedLatestVersion)
            .GreaterThanOrEqualTo(0)
            .When(x => x.ExpectedLatestVersion.HasValue);
        RuleFor(x => x.ReasonCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.EvidenceReference).MaximumLength(500);
    }
}
