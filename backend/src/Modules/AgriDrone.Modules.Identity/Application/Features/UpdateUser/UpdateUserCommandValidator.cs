using AgriDrone.SharedKernel.Domain;
using FluentValidation;

namespace AgriDrone.Modules.Identity.Application.Features.UpdateUser
{
    internal sealed class UpdateUserCommandValidator : AbstractValidator<UpdateUserCommand>
    {
        public UpdateUserCommandValidator()
        {
            RuleFor(x => x.fullName)
                .NotEmpty().WithMessage("Full name is required.")
                .MaximumLength(150);

            RuleFor(x => x.phone)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("Phone number is required.")
                .MaximumLength(PhoneNumberNormalizer.MaxRawLength)
                .Must(PhoneNumberNormalizer.IsValid)
                .WithMessage("Phone number must be a valid Vietnamese number (10 to 11 digits).");
        }
    }
}
