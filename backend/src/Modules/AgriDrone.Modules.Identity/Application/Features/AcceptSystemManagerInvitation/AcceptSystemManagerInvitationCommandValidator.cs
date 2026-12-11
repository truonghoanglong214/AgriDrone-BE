using AgriDrone.SharedKernel.Domain;
using FluentValidation;

namespace AgriDrone.Modules.Identity.Application.Features.AcceptSystemManagerInvitation;

internal sealed class AcceptSystemManagerInvitationCommandValidator
    : AbstractValidator<AcceptSystemManagerInvitationCommand>
{
    public AcceptSystemManagerInvitationCommandValidator()
    {
        RuleFor(command => command.Token)
            .NotEmpty()
            .MaximumLength(512);

        When(
            command => command.Password is not null,
            () => RuleFor(command => command.Password!)
                .NotEmpty()
                .MinimumLength(8));

        When(
            command => command.FullName is not null,
            () => RuleFor(command => command.FullName!)
                .NotEmpty()
                .MaximumLength(150));

        When(
            command => !string.IsNullOrWhiteSpace(command.Phone),
            () => RuleFor(command => command.Phone!)
                .MaximumLength(PhoneNumberNormalizer.MaxRawLength)
                .Must(PhoneNumberNormalizer.IsValid)
                .WithMessage("Phone number must be a valid Vietnamese number (10 to 11 digits)."));
    }
}