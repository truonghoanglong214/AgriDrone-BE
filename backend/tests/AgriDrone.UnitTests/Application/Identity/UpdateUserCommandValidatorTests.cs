using AgriDrone.Modules.Identity.Application.Features.UpdateUser;
using Xunit;

namespace AgriDrone.UnitTests.Application.Identity;

public sealed class UpdateUserCommandValidatorTests
{
    private readonly UpdateUserCommandValidator _validator = new();

    [Fact]
    public void ValidateReturnsProperPhoneRequiredMessageWhenPhoneIsEmpty()
    {
        var result = _validator.Validate(new UpdateUserCommand("Nguyen Van A", string.Empty));

        Assert.False(result.IsValid);
        var phoneError = Assert.Single(result.Errors, e => e.PropertyName == nameof(UpdateUserCommand.phone));
        Assert.Equal("Phone number is required.", phoneError.ErrorMessage);
    }

    [Theory]
    [InlineData("090123")]
    [InlineData("090123456789")]
    [InlineData("0901 234 567 890")]
    [InlineData("090-abc-1234")]
    public void ValidateRejectsInvalidOrOverlengthPhone(string phone)
    {
        var result = _validator.Validate(new UpdateUserCommand("Nguyen Van A", phone));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateUserCommand.phone));
    }

    [Theory]
    [InlineData("0901234567")]
    [InlineData("+84 901-234-567")]
    [InlineData("02838123456")]
    public void ValidateAcceptsValidVietnamesePhone(string phone)
    {
        var result = _validator.Validate(new UpdateUserCommand("Nguyen Van A", phone));

        Assert.True(result.IsValid);
    }
}
