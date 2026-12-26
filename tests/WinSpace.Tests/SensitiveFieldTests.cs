using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class SensitiveFieldTests
{
    [Theory]
    [InlineData("Password", null)]
    [InlineData("Enter passcode", null)]
    [InlineData(null, "pwd")]
    [InlineData("PIN", null)]
    [InlineData("One-time code", null)]
    [InlineData("Verification code", null)]
    [InlineData("CVV", null)]
    [InlineData(null, "cardNumber")]
    [InlineData(null, "cc-number")]
    [InlineData("Credit card", null)]
    [InlineData("Expiration date", null)]
    [InlineData("IBAN", null)]
    [InlineData("Social Security number", null)]
    [InlineData("API key", null)]
    [InlineData(null, "access_token")]
    [InlineData("Recovery phrase", null)]
    [InlineData("2FA code", null)]
    public void Skips_secret_fields(string? name, string? id)
    {
        Assert.True(SensitiveField.Is(name, id));
    }

    [Theory]
    [InlineData("Message #general", null)]
    [InlineData("Search", null)]
    [InlineData("Pinned messages", null)]   // "pin" only as a whole word
    [InlineData("Spinner label", null)]
    [InlineData("Comment", "comment-box")]
    [InlineData("Subject", null)]
    [InlineData(null, null)]
    public void Leaves_ordinary_boxes_alone(string? name, string? id)
    {
        Assert.False(SensitiveField.Is(name, id));
    }
}
