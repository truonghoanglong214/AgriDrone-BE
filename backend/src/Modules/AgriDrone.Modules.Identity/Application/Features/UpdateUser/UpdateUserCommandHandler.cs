using AgriDrone.Modules.Identity.Application.Errors;
using AgriDrone.Modules.Identity.Application.Abstractions.Persistence;
using AgriDrone.Modules.Identity.Domain.Users;
using AgriDrone.SharedKernel.Application;
using AgriDrone.SharedKernel.Application.Abstractions.Execution;
using AgriDrone.SharedKernel.Domain;
using MediatR;

namespace AgriDrone.Modules.Identity.Application.Features.UpdateUser
{
    internal sealed class UpdateUserCommandHandler(
        IUserRepository userRepository,
        IExecutionContext executionContext,
        IIdentityUnitOfWork unitOfWork) : IRequestHandler<UpdateUserCommand, Result<UpdateUserResponse>>
    {
        public async Task<Result<UpdateUserResponse>>  Handle(UpdateUserCommand request, CancellationToken cancellationToken)
        {
            if (executionContext.ActorId is not Guid currentUserId)
                return Result.Failure<UpdateUserResponse>(AuthenticationError.CurrentUserRequired());

            var user = await userRepository.GetByIdAsync(currentUserId, cancellationToken);
            if (user is null)
                return Result.Failure<UpdateUserResponse>(UserError.NotFound(currentUserId));

            var now = DateTimeOffset.UtcNow;
            var normalizedPhone = PhoneNumberNormalizer.NormalizeRequired(request.phone, nameof(request.phone));
            user.UpdateProfile(request.fullName, normalizedPhone, now);
            userRepository.Update(user);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return Result.Success(
                new UpdateUserResponse(
                    user.FullName,
                    user.Phone,
                    now));
        }
    }
}
