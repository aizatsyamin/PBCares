using PbCares.Core;
using Xunit;

namespace PbCares.Portal.Authentication.Tests;

public class MalaysianMobileTests
{
    [Theory]
    [InlineData("12-345 6789", "+60123456789")]
    [InlineData("012-345 6789", "+60123456789")]
    [InlineData("011-1234 5678", "+601112345678")]
    public void Normalises_valid_local_numbers(string input, string expected)
    {
        Assert.True(MalaysianMobile.TryNormalise(input, out var actual));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("abc0123456789")]
    [InlineData("012/3456789")]
    [InlineData("+60123456789")]
    [InlineData("0123456789\n")]
    public void Rejects_invalid_numbers_and_characters(string? input)
    {
        Assert.False(MalaysianMobile.TryNormalise(input, out var actual));
        Assert.Equal(string.Empty, actual);
    }
}
