using AgriDrone.SharedKernel.Domain;
using Xunit;

namespace AgriDrone.UnitTests.Domain.SharedKernel;

public sealed class PhoneNumberNormalizerTests
{
    [Theory]
    [InlineData("0901234567", "0901234567")]
    [InlineData(" 0901 234 567 ", "0901234567")]
    [InlineData("+84 901-234-567", "0901234567")]
    [InlineData("84901234567", "0901234567")]
    [InlineData("02838123456", "02838123456")]
    [InlineData("(028) 3812.3456", "02838123456")]
    [InlineData("+842838123456", "02838123456")]
    public void TryNormalizeAcceptsValidVietnamesePhones(string raw, string expected)
    {
        var success = PhoneNumberNormalizer.TryNormalize(raw, out var normalized);

        Assert.True(success);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("090-abc-1234")]
    [InlineData("090123456")]
    [InlineData("090123456789")]
    [InlineData("0901 234 5678 9")]
    [InlineData("1901234567")]
    [InlineData("0090123456")]
    [InlineData("09+01234567")]
    [InlineData("+14155552671")]
    public void TryNormalizeRejectsInvalidPhones(string? raw)
    {
        var success = PhoneNumberNormalizer.TryNormalize(raw, out var normalized);

        Assert.False(success);
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void NormalizeRequiredThrowsForInvalidOrOverlengthPhone()
    {
        Assert.Throws<ArgumentException>(() => PhoneNumberNormalizer.NormalizeRequired("090123456", "phone"));
        Assert.Throws<ArgumentException>(() => PhoneNumberNormalizer.NormalizeRequired("0901 234 567 890", "phone"));
    }
}
