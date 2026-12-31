using Bunit;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Client.Services;
using CommandSynergy.Components.Account;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace CommandSynergy.WebUI.Tests.Components;

public sealed class AccountAccessPanelTests : BunitContext
{
    [Fact]
    public async Task Email_entry_submits_the_labeled_address()
    {
        var submittedEmail = string.Empty;
        var cut = Render<AccountAccessPanel>(parameters => parameters
            .Add(component => component.State, new AccountAccessState.EmailEntry(string.Empty))
            .Add(component => component.RequestCodeRequested, EventCallback.Factory.Create<string>(
                this,
                email => submittedEmail = email)));

        cut.Find("label[for='account-email']").TextContent.Should().Contain("Email");
        await cut.Find("#account-email").TriggerEventAsync(
            "oninput",
            new ChangeEventArgs { Value = "player@example.com" });
        await cut.Find("button[type='submit']").ClickAsync();

        submittedEmail.Should().Be("player@example.com");
    }

    [Fact]
    public void Code_entry_announces_the_pending_state_and_uses_one_time_code_autofill()
    {
        var cut = Render<AccountAccessPanel>(parameters => parameters
            .Add(component => component.State, new AccountAccessState.CodeEntry(
                "player@example.com",
                Guid.NewGuid(),
                DateTimeOffset.UtcNow.AddMinutes(5),
                new AccountAccessNotice("If the address can receive email, a sign-in code is on its way.", AccountAccessNoticeKind.Information))));

        cut.Find("[role='status']").TextContent.Should().Contain("a sign-in code is on its way");
        cut.Find("#account-code").GetAttribute("autocomplete").Should().Be("one-time-code");
        cut.Find("label[for='account-code']").TextContent.Should().Contain("One-time code");
    }

    [Fact]
    public void Invalid_code_is_exposed_as_an_accessible_error()
    {
        var cut = Render<AccountAccessPanel>(parameters => parameters
            .Add(component => component.State, new AccountAccessState.CodeEntry(
                "player@example.com",
                Guid.NewGuid(),
                DateTimeOffset.UtcNow.AddMinutes(5),
                new AccountAccessNotice("That code is not valid or has expired. Request a new one and try again.", AccountAccessNoticeKind.Error))));

        cut.Find("[role='alert']").TextContent.Should().Contain("not valid or has expired");
    }

    [Fact]
    public async Task Use_different_email_clears_the_one_time_code()
    {
        var useDifferentEmailRequested = false;
        var cut = Render<AccountAccessPanel>(parameters => parameters
            .Add(component => component.State, new AccountAccessState.CodeEntry(
                "player@example.com",
                Guid.NewGuid(),
                DateTimeOffset.UtcNow.AddMinutes(5)))
            .Add(component => component.UseDifferentEmailRequested, EventCallback.Factory.Create(
                this,
                () => useDifferentEmailRequested = true)));
        await cut.Find("#account-code").TriggerEventAsync(
            "oninput",
            new ChangeEventArgs { Value = "123456" });

        await cut.Find("button[type='button']").ClickAsync();

        useDifferentEmailRequested.Should().BeTrue();
        cut.Find("#account-code").GetAttribute("value").Should().BeEmpty();
    }

    [Fact]
    public async Task Signed_in_state_shows_identity_and_sign_out_action()
    {
        var signOutRequested = false;
        var cut = Render<AccountAccessPanel>(parameters => parameters
            .Add(component => component.State, new AccountAccessState.SignedIn(new AccountSessionContract
            {
                Account = new AccountIdentityContract
                {
                    AccountId = Guid.NewGuid(),
                    Email = "player@example.com",
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                },
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(1),
            }))
            .Add(component => component.SignOutRequested, EventCallback.Factory.Create(
                this,
                () => signOutRequested = true)));

        cut.Find("[role='status']").TextContent.Should().Contain("player@example.com");
        await cut.Find("button[type='button']").ClickAsync();

        signOutRequested.Should().BeTrue();
    }
}
