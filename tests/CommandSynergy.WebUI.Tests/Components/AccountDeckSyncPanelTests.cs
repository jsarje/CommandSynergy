using Bunit;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Client.Services;
using CommandSynergy.Components.Account;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace CommandSynergy.WebUI.Tests.Components;

public sealed class AccountDeckSyncPanelTests : BunitContext
{
    [Fact]
    public void Loading_state_is_announced_without_reporting_a_sync_result()
    {
        var cut = Render<AccountDeckSyncPanel>(parameters => parameters
            .Add(component => component.IsLoading, true)
            .Add(component => component.Snapshot, AccountDeckSyncDocument.Empty));

        cut.Find("[role='status']").TextContent.Should().Contain("Loading and synchronizing");
        cut.Markup.Should().NotContain("synchronized.");
    }

    [Fact]
    public async Task Offline_state_explains_local_safety_and_offers_retry()
    {
        var retryRequested = false;
        var cut = Render<AccountDeckSyncPanel>(parameters => parameters
            .Add(component => component.Snapshot, new AccountDeckSyncDocument(
                Guid.NewGuid(),
                null,
                Array.Empty<AccountDeckMutationBatchRequestContract>(),
                "The account service is offline.",
                null))
            .Add(component => component.RetryRequested, EventCallback.Factory.Create(
                this,
                () => retryRequested = true)));

        cut.Find("[role='alert']").TextContent.Should().Contain("preserved here");
        await cut.Find("button").ClickAsync();

        retryRequested.Should().BeTrue();
    }

    [Fact]
    public async Task Migration_conflict_shows_explicit_choices_for_the_browser_record()
    {
        var selectedBrowserDeckId = string.Empty;
        var cut = Render<AccountDeckSyncPanel>(parameters => parameters
            .Add(component => component.Snapshot, new AccountDeckSyncDocument(
                Guid.NewGuid(),
                new AccountDeckLibraryContract
                {
                    RevisionNumber = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Decks = [],
                },
                Array.Empty<AccountDeckMutationBatchRequestContract>(),
                null,
                null)
            {
                MigrationConflicts =
                [
                    new AccountDeckMigrationConflict("browser-deck", "account-deck", "Shared Deck"),
                ],
                MigrationRecords =
                [
                    new AccountDeckMigrationRecord(
                        "browser-deck",
                        "account-deck",
                        AccountDeckMigrationRecordStatus.NeedsResolution,
                        null),
                ],
            })
            .Add(component => component.KeepSeparateMigrationCopyRequested, EventCallback.Factory.Create<string>(
                this,
                browserDeckId => selectedBrowserDeckId = browserDeckId)));

        cut.Find("[role='alert']").TextContent.Should().Contain("Shared Deck");
        await cut.FindAll("button")[1].ClickAsync();

        selectedBrowserDeckId.Should().Be("browser-deck");
    }

    [Fact]
    public void Skipped_migration_records_are_not_reported_as_completed()
    {
        var cut = Render<AccountDeckSyncPanel>(parameters => parameters
            .Add(component => component.Snapshot, new AccountDeckSyncDocument(
                Guid.NewGuid(),
                new AccountDeckLibraryContract
                {
                    RevisionNumber = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Decks = [],
                },
                Array.Empty<AccountDeckMutationBatchRequestContract>(),
                null,
                null)
            {
                MigrationRecords =
                [
                    new AccountDeckMigrationRecord(
                        "browser-deck",
                        "browser-deck",
                        AccountDeckMigrationRecordStatus.Skipped,
                        null),
                ],
            }));

        cut.Find("[role='status']").TextContent.Should().Contain("1 record(s) were not migrated");
        cut.Markup.Should().NotContain("Browser migration complete");
    }

    [Fact]
    public async Task Account_library_conflict_offers_account_or_browser_resolution()
    {
        var resolutions = new List<AccountDeckSyncConflictResolution>();
        var cut = Render<AccountDeckSyncPanel>(parameters => parameters
            .Add(component => component.Snapshot, new AccountDeckSyncDocument(
                Guid.NewGuid(),
                new AccountDeckLibraryContract
                {
                    RevisionNumber = 1,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Decks = [],
                },
                Array.Empty<AccountDeckMutationBatchRequestContract>(),
                null,
                new AccountDeckSyncConflict(
                    Guid.NewGuid(),
                    Array.Empty<AccountDeckMutationResultContract>())))
            .Add(component => component.ResolveSyncConflictRequested, EventCallback.Factory.Create<AccountDeckSyncConflictResolution>(
                this,
                resolution => resolutions.Add(resolution))));

        var buttons = cut.FindAll("button");
        buttons.Should().HaveCount(2);
        await buttons[0].ClickAsync();
        await buttons[1].ClickAsync();

        resolutions.Should().Equal(
            AccountDeckSyncConflictResolution.UseAccountLibrary,
            AccountDeckSyncConflictResolution.KeepBrowserLibrary);
    }
}
