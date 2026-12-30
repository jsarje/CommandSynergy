using CommandSynergy.Domain.Accounts;
using FluentAssertions;

namespace CommandSynergy.Domain.Tests.Accounts;

public sealed class EmailAddressTests
{
    [Theory]
    [InlineData("  Player@Example.COM  ", "player@example.com")]
    [InlineData("player@example.com", "player@example.com")]
    public void TryCreate_normalizes_valid_email_addresses(string input, string expected)
    {
        var isValid = EmailAddress.TryCreate(input, out var emailAddress);

        isValid.Should().BeTrue();
        emailAddress.Should().NotBeNull();
        emailAddress!.Value.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("player")]
    [InlineData("Player <player@example.com>")]
    [InlineData("player@@example.com")]
    public void TryCreate_rejects_invalid_or_display_name_addresses(string? input)
    {
        var isValid = EmailAddress.TryCreate(input, out var emailAddress);

        isValid.Should().BeFalse();
        emailAddress.Should().BeNull();
    }

    [Fact]
    public void TryCreate_rejects_addresses_over_the_mailbox_limit()
    {
        var input = $"{new string('a', 243)}@example.com";

        var isValid = EmailAddress.TryCreate(input, out var emailAddress);

        isValid.Should().BeFalse();
        emailAddress.Should().BeNull();
    }
}
