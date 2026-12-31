using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Decks.Portability;
using CommandSynergy.Client.Services;
using FluentAssertions;

namespace CommandSynergy.WebUI.Tests.Services;

public sealed class AccountDeckSyncStateTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");

    [Fact]
    public async Task Offline_local_edits_remain_pending_until_the_server_acknowledges_them()
    {
        var storage = new MemoryLocalStorageStringStore();
        var api = new StubAccountDeckApiClient(CreateLibrary());
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        await syncState.HydrateAsync();
        await syncState.SetAccountAsync(Guid.NewGuid());
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Pending);
        await syncState.RefreshLatestAsync();

        var localLibraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            syncState);
        await localLibraryState.HydrateAsync();

        await localLibraryState.SaveImportedDeckAsync(CreateDeck("deck-1", "Atraxa Blink"), setActive: true);

        localLibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("deck-1");
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Pending);
        syncState.Snapshot.PendingBatches.Should().ContainSingle();
        syncState.Snapshot.LatestSynchronizedLibrary!.Decks.Should().BeEmpty();

        api.FailMutationRequests = true;
        await syncState.SyncPendingAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Offline);
        syncState.Snapshot.PendingBatches.Should().ContainSingle();
        syncState.Snapshot.LatestSynchronizedLibrary!.Decks.Should().BeEmpty();

        var reloadedState = new AccountDeckSyncState(
            new AccountDeckSyncStore(storage),
            api);
        await reloadedState.HydrateAsync();
        reloadedState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Offline);
        reloadedState.Snapshot.PendingBatches.Should().ContainSingle();
        var persistedLibraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            reloadedState);
        await persistedLibraryState.HydrateAsync();
        persistedLibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("deck-1");

        api.FailMutationRequests = false;
        await reloadedState.SyncPendingAsync();

        reloadedState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
        reloadedState.Snapshot.PendingBatches.Should().BeEmpty();
        reloadedState.Snapshot.LatestSynchronizedLibrary!.Decks.Should().ContainSingle()
            .Which.Deck.Name.Should().Be("Atraxa Blink");
    }

    [Fact]
    public async Task Pending_mutations_wait_for_the_latest_account_library_before_sync()
    {
        var storage = new MemoryLocalStorageStringStore();
        var api = new StubAccountDeckApiClient(CreateLibrary())
        {
            FailLibraryRequests = true,
        };
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        await syncState.SetAccountAsync(Guid.NewGuid());

        var localLibraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            syncState);
        await localLibraryState.HydrateAsync();
        await localLibraryState.SaveImportedDeckAsync(CreateDeck("deck-1", "Atraxa Blink"), setActive: true);

        await syncState.SyncPendingAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Offline);
        syncState.Snapshot.LatestSynchronizedLibrary.Should().BeNull();
        syncState.Snapshot.PendingBatches.Should().ContainSingle();
        api.MutationRequests.Should().Be(0);

        api.FailLibraryRequests = false;
        await syncState.SyncPendingAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
        syncState.Snapshot.PendingBatches.Should().BeEmpty();
        api.MutationRequests.Should().Be(1);
        syncState.Snapshot.LatestSynchronizedLibrary!.Decks.Should().ContainSingle()
            .Which.Deck.Name.Should().Be("Atraxa Blink");
    }

    [Fact]
    public async Task Sign_out_moves_unsent_mutations_to_account_bound_recovery()
    {
        var storage = new MemoryLocalStorageStringStore();
        var api = new StubAccountDeckApiClient(CreateLibrary());
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            syncState);
        var accountId = Guid.NewGuid();

        await libraryState.HydrateAsync();
        await syncState.SetAccountAsync(accountId);
        await syncState.RefreshLatestAsync();
        await libraryState.SaveImportedDeckAsync(CreateDeck("deck-1", "Atraxa Blink"), setActive: true);
        var unsentBatch = syncState.Snapshot.PendingBatches.Single();

        await libraryState.DisconnectAccountAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.SignedOut);
        syncState.Snapshot.AccountId.Should().BeNull();
        syncState.Snapshot.LatestSynchronizedLibrary.Should().BeNull();
        syncState.Snapshot.PendingBatches.Should().BeEmpty();
        syncState.Snapshot.RecoveryAccountId.Should().Be(accountId);
        syncState.Snapshot.RecoveryBatches.Should().ContainSingle().Which.Should().BeEquivalentTo(unsentBatch);
        libraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("deck-1");

        var reloadedState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        await reloadedState.HydrateAsync();
        reloadedState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.SignedOut);
        reloadedState.Snapshot.RecoveryAccountId.Should().Be(accountId);
        await FluentActions.Awaiting(() => reloadedState.SetAccountAsync(Guid.NewGuid()))
            .Should()
            .ThrowAsync<InvalidOperationException>();
        await reloadedState.SetAccountAsync(accountId);

        reloadedState.Snapshot.PendingBatches.Should().ContainSingle().Which.Should().BeEquivalentTo(unsentBatch);
        reloadedState.Snapshot.RecoveryAccountId.Should().BeNull();
        reloadedState.Snapshot.RecoveryBatches.Should().BeEmpty();
        api.MutationRequests.Should().Be(0);
    }

    [Fact]
    public async Task Sign_out_without_pending_mutations_keeps_local_decks_bound_to_their_account()
    {
        var storage = new MemoryLocalStorageStringStore();
        var formerDeck = CreateDeck("former-account-deck", "Former Account Deck");
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            formerDeck.ImportedDeckId,
            [formerDeck],
            Now));

        var formerAccountId = Guid.NewGuid();
        var api = new StubAccountDeckApiClient(CreateLibrary(
            1,
            formerDeck.ImportedDeckId,
            CreateAccountDeck(formerDeck, 1)));
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();
        await libraryState.ConnectAccountAsync(formerAccountId);

        syncState.Snapshot.PendingBatches.Should().BeEmpty();
        api.MutationRequests.Should().Be(0);

        await libraryState.DisconnectAccountAsync();

        var reloadedSyncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var reloadedLibraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            reloadedSyncState);
        await reloadedLibraryState.HydrateAsync();
        api.SetLibrary(CreateLibrary());

        AccountDeckAccountMismatchException? accountMismatch = null;
        try
        {
            await reloadedLibraryState.ConnectAccountAsync(Guid.NewGuid());
        }
        catch (AccountDeckAccountMismatchException exception)
        {
            accountMismatch = exception;
        }

        api.MutationRequests.Should().Be(0);
        reloadedSyncState.Snapshot.PendingBatches.Should().BeEmpty();
        accountMismatch.Should().NotBeNull();
        reloadedSyncState.Snapshot.AccountId.Should().BeNull();
        reloadedSyncState.Snapshot.RecoveryAccountId.Should().Be(formerAccountId);
        reloadedLibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be(formerDeck.ImportedDeckId);
    }

    [Fact]
    public async Task Disconnect_keeps_active_account_work_if_recovery_cannot_be_persisted()
    {
        var storage = new MemoryLocalStorageStringStore();
        var api = new StubAccountDeckApiClient(CreateLibrary());
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            syncState);
        var accountId = Guid.NewGuid();

        await libraryState.HydrateAsync();
        await syncState.SetAccountAsync(accountId);
        await syncState.RefreshLatestAsync();
        await libraryState.SaveImportedDeckAsync(CreateDeck("deck-1", "Atraxa Blink"), setActive: true);
        var activeSnapshot = syncState.Snapshot;
        storage.FailWrites = true;

        await FluentActions.Awaiting(() => syncState.DisconnectAccountAsync())
            .Should()
            .ThrowAsync<AccountDeckRecoveryException>();

        syncState.Snapshot.AccountId.Should().Be(accountId);
        syncState.Snapshot.PendingBatches.Should().BeEquivalentTo(activeSnapshot.PendingBatches);

        var reloadedState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        await reloadedState.HydrateAsync();
        reloadedState.Snapshot.AccountId.Should().Be(accountId);
        reloadedState.Snapshot.PendingBatches.Should().BeEquivalentTo(activeSnapshot.PendingBatches);
    }

    [Fact]
    public async Task Migration_after_sync_cache_loss_reconciles_using_stable_account_deck_ids()
    {
        var storage = new MemoryLocalStorageStringStore();
        var browserDeck = CreateDeck("deck-1", "Atraxa Blink");
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            browserDeck.ImportedDeckId,
            [browserDeck],
            Now));

        var api = new StubAccountDeckApiClient(CreateLibrary(
            revisionNumber: 1,
            activeImportedDeckId: browserDeck.ImportedDeckId,
            CreateAccountDeck(browserDeck, revisionNumber: 1)));
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();

        await libraryState.ConnectAccountAsync(Guid.NewGuid());

        api.MutationRequests.Should().Be(0);
        syncState.Snapshot.MigrationRecords.Should().ContainSingle()
            .Which.Should().Be(new AccountDeckMigrationRecord(
                browserDeck.ImportedDeckId,
                browserDeck.ImportedDeckId,
                AccountDeckMigrationRecordStatus.Acknowledged,
                null));
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Migration_after_sync_cache_loss_conflicts_when_same_id_has_different_content()
    {
        var storage = new MemoryLocalStorageStringStore();
        var browserDeck = CreateDeck("deck-1", "Atraxa Blink", "browser-commander");
        var accountDeck = CreateDeck("deck-1", "Atraxa Blink", "account-commander");
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            browserDeck.ImportedDeckId,
            [browserDeck],
            Now));

        var api = new StubAccountDeckApiClient(CreateLibrary(
            revisionNumber: 1,
            activeImportedDeckId: accountDeck.ImportedDeckId,
            CreateAccountDeck(accountDeck, revisionNumber: 1)));
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();

        await libraryState.ConnectAccountAsync(Guid.NewGuid());

        syncState.Snapshot.Conflict.Should().NotBeNull();
        syncState.Snapshot.Conflict!.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Conflict);
        syncState.Snapshot.MigrationRecords.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMigrationRecordStatus.Conflict);
        api.MutationRequests.Should().Be(1);
        api.Library.Decks.Should().ContainSingle()
            .Which.Deck.NormalizedDeck.CommanderCardIds.Should().ContainSingle()
            .Which.Should().Be("account-commander");
        libraryState.Library.Decks.Should().ContainSingle()
            .Which.NormalizedDeck.CommanderCardIds.Should().ContainSingle()
            .Which.Should().Be("browser-commander");
    }

    [Fact]
    public async Task First_account_connection_migrates_browser_decks_once_by_stable_record_id()
    {
        var storage = new MemoryLocalStorageStringStore();
        var firstDeck = CreateDeck("deck-1", "Atraxa Blink");
        var activeDeck = CreateDeck("deck-2", "Muldrotha Value");
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            activeDeck.ImportedDeckId,
            [firstDeck, activeDeck],
            Now));

        var api = new StubAccountDeckApiClient(CreateLibrary())
        {
            FailLibraryRequests = true,
        };
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();

        var accountId = Guid.NewGuid();
        await libraryState.ConnectAccountAsync(accountId);

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Offline);
        syncState.Snapshot.PendingBatches.Should().BeEmpty();
        libraryState.Library.Decks.Should().HaveCount(2);
        libraryState.Library.ActiveDeckId.Should().Be("deck-2");
        api.MutationRequests.Should().Be(0);

        api.FailLibraryRequests = false;
        await libraryState.ConnectAccountAsync(accountId);

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
        api.MutationRequests.Should().Be(3);
        api.Library.Decks.Select(static deck => deck.Deck.ImportedDeckId)
            .Should()
            .BeEquivalentTo("deck-1", "deck-2");
        api.Library.Decks.Should().OnlyContain(static deck => deck.RevisionNumber == 1);
        api.Library.RevisionNumber.Should().Be(3);
        api.Library.ActiveImportedDeckId.Should().Be("deck-2");

        await libraryState.ConnectAccountAsync(accountId);

        api.MutationRequests.Should().Be(3);
        api.Library.Decks.Should().OnlyContain(static deck => deck.RevisionNumber == 1);
        api.Library.RevisionNumber.Should().Be(3);
    }

    [Fact]
    public async Task First_account_connection_in_a_new_browser_restores_the_account_library()
    {
        var storage = new MemoryLocalStorageStringStore();
        var accountDeck = CreateDeck("account-deck", "Muldrotha Value");
        var api = new StubAccountDeckApiClient(CreateLibrary(
            revisionNumber: 2,
            activeImportedDeckId: accountDeck.ImportedDeckId,
            CreateAccountDeck(accountDeck, revisionNumber: 1)));
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();
        var accountId = Guid.NewGuid();

        await libraryState.ConnectAccountAsync(accountId);

        libraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be(accountDeck.ImportedDeckId);
        libraryState.Library.ActiveDeckId.Should().Be(accountDeck.ImportedDeckId);

        var updatedAccountDeck = accountDeck with { Name = "Muldrotha Control" };
        api.SetLibrary(CreateLibrary(
            revisionNumber: 3,
            activeImportedDeckId: updatedAccountDeck.ImportedDeckId,
            CreateAccountDeck(updatedAccountDeck, revisionNumber: 2)));
        var reloadedState = new ImportedDeckLibraryState(
            new ImportedDeckLibraryStore(storage, new ImportedDeckLibrarySerializer(), TimeProvider.System),
            TimeProvider.System,
            new AccountDeckSyncState(new AccountDeckSyncStore(storage), api));
        await reloadedState.HydrateAsync();

        await reloadedState.ConnectAccountAsync(accountId);

        reloadedState.Library.Decks.Should().ContainSingle()
            .Which.Name.Should().Be(updatedAccountDeck.Name);
        reloadedState.Library.ActiveDeckId.Should().Be(accountDeck.ImportedDeckId);
        api.MutationRequests.Should().Be(0);
    }

    [Fact]
    public async Task Partial_migration_persists_per_record_acknowledgment_and_retries_unsynchronized_decks()
    {
        var browserDecks = new[]
        {
            CreateDeck("deck-a", "Deck A"),
            CreateDeck("deck-b", "Deck B"),
            CreateDeck("deck-c", "Deck C"),
        };
        var scenario = await CreateMigrationScenario(
            browserDecks,
            Array.Empty<ImportedDeckRecord>(),
            "deck-a",
            failMutationRequestNumber: 2);

        scenario.LibraryState.Library.Decks.Select(static deck => deck.ImportedDeckId)
            .Should().BeEquivalentTo("deck-a", "deck-b", "deck-c");
        scenario.Api.Library.Decks.Should().ContainSingle()
            .Which.Deck.ImportedDeckId.Should().Be("deck-a");
        scenario.SyncState.Snapshot.MigrationRecords.Should().BeEquivalentTo(
        [
            new AccountDeckMigrationRecord(
                "deck-a",
                "deck-a",
                AccountDeckMigrationRecordStatus.Acknowledged,
                null),
            new AccountDeckMigrationRecord(
                "deck-b",
                "deck-b",
                AccountDeckMigrationRecordStatus.Retry,
                "The account API is offline."),
            new AccountDeckMigrationRecord(
                "deck-c",
                "deck-c",
                AccountDeckMigrationRecordStatus.Pending,
                null),
        ]);
        scenario.SyncState.Snapshot.PendingBatches.Should().HaveCount(3);
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Offline);

        var reloadedSyncState = new AccountDeckSyncState(
            new AccountDeckSyncStore(scenario.Storage),
            scenario.Api);
        await reloadedSyncState.HydrateAsync();
        reloadedSyncState.Snapshot.MigrationRecords.Should().BeEquivalentTo(
            scenario.SyncState.Snapshot.MigrationRecords);
        reloadedSyncState.Snapshot.PendingBatches.Should().HaveCount(3);

        scenario.Api.FailMutationRequestNumber = null;
        await scenario.LibraryState.RetryMigrationAsync();

        scenario.LibraryState.Library.Decks.Should().HaveCount(3);
        scenario.Api.Library.Decks.Select(static deck => deck.Deck.ImportedDeckId)
            .Should().BeEquivalentTo("deck-a", "deck-b", "deck-c");
        scenario.Api.Library.ActiveImportedDeckId.Should().Be("deck-a");
        scenario.SyncState.Snapshot.MigrationRecords.Should().OnlyContain(record =>
            record.Status == AccountDeckMigrationRecordStatus.Acknowledged);
        scenario.SyncState.Snapshot.PendingBatches.Should().BeEmpty();
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Migration_name_conflict_can_update_the_existing_account_deck()
    {
        var scenario = await CreateMigrationScenario(
            CreateDeck("browser-deck", "Shared Deck", "browser-commander"),
            CreateDeck("account-deck", "Shared Deck", "account-commander"));

        scenario.SyncState.Snapshot.MigrationConflicts.Should().ContainSingle()
            .Which.Should().Be(new AccountDeckMigrationConflict(
                "browser-deck",
                "account-deck",
                "Shared Deck"));
        scenario.Api.MutationRequests.Should().Be(0);

        await scenario.LibraryState.ResolveMigrationConflictAsync(
            "browser-deck",
            AccountDeckMigrationResolution.UpdateExisting);

        scenario.LibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("account-deck");
        scenario.Api.Library.Decks.Should().ContainSingle();
        scenario.Api.Library.Decks.Single().Deck.ImportedDeckId.Should().Be("account-deck");
        scenario.Api.Library.Decks.Single().Deck.NormalizedDeck.CommanderCardIds.Should()
            .ContainSingle().Which.Should().Be("browser-commander");
        scenario.Api.Library.Decks.Single().RevisionNumber.Should().Be(2);
        scenario.SyncState.Snapshot.MigrationConflicts.Should().BeEmpty();
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Migration_name_conflict_can_keep_a_separate_copy()
    {
        var scenario = await CreateMigrationScenario(
            CreateDeck("browser-deck", "Shared Deck", "browser-commander"),
            CreateDeck("account-deck", "Shared Deck", "account-commander"),
            CreateDeck("other-account-deck", "Shared Deck 001", "other-commander"));

        await scenario.LibraryState.ResolveMigrationConflictAsync(
            "browser-deck",
            AccountDeckMigrationResolution.KeepSeparateCopy);

        scenario.LibraryState.Library.Decks.Should().ContainSingle()
            .Which.Name.Should().Be("Shared Deck 002");
        scenario.LibraryState.Library.ActiveDeckId.Should().Be("browser-deck");
        scenario.Api.Library.Decks.Should().HaveCount(3);
        scenario.Api.Library.Decks.Should().ContainSingle(deck =>
            deck.Deck.ImportedDeckId == "account-deck"
            && deck.Deck.Name == "Shared Deck"
            && deck.Deck.NormalizedDeck.CommanderCardIds.Single() == "account-commander");
        scenario.Api.Library.Decks.Should().ContainSingle(deck =>
            deck.Deck.ImportedDeckId == "browser-deck"
            && deck.Deck.Name == "Shared Deck 002"
            && deck.Deck.NormalizedDeck.CommanderCardIds.Single() == "browser-commander");
        scenario.Api.Library.Decks.Should().ContainSingle(deck =>
            deck.Deck.ImportedDeckId == "other-account-deck"
            && deck.Deck.Name == "Shared Deck 001");
        scenario.Api.Library.ActiveImportedDeckId.Should().Be("browser-deck");
        scenario.SyncState.Snapshot.MigrationConflicts.Should().BeEmpty();
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Distinct_browser_records_keep_distinct_migration_statuses_for_the_same_account_deck()
    {
        var scenario = await CreateMigrationScenario(
            [
                CreateDeck("browser-deck-a", "Shared Deck", "commander-a"),
                CreateDeck("browser-deck-b", "Shared Deck", "commander-b"),
            ],
            [CreateDeck("account-deck", "Shared Deck", "account-commander")],
            "browser-deck-a");

        scenario.SyncState.Snapshot.MigrationRecords.Should().BeEquivalentTo(
        [
            new AccountDeckMigrationRecord(
                "browser-deck-a",
                "account-deck",
                AccountDeckMigrationRecordStatus.NeedsResolution,
                null),
            new AccountDeckMigrationRecord(
                "browser-deck-b",
                "account-deck",
                AccountDeckMigrationRecordStatus.NeedsResolution,
                null),
        ]);
        scenario.SyncState.Snapshot.MigrationConflicts.Should().HaveCount(2);
        scenario.Api.MutationRequests.Should().Be(0);

        await scenario.LibraryState.ResolveMigrationConflictAsync(
            "browser-deck-a",
            AccountDeckMigrationResolution.UpdateExisting);

        scenario.SyncState.Snapshot.MigrationRecords.Should().BeEquivalentTo(
        [
            new AccountDeckMigrationRecord(
                "browser-deck-a",
                "account-deck",
                AccountDeckMigrationRecordStatus.Acknowledged,
                null),
            new AccountDeckMigrationRecord(
                "browser-deck-b",
                "account-deck",
                AccountDeckMigrationRecordStatus.NeedsResolution,
                null),
        ]);
        scenario.SyncState.Snapshot.MigrationConflicts.Should().ContainSingle()
            .Which.BrowserImportedDeckId.Should().Be("browser-deck-b");
    }

    [Fact]
    public async Task Identical_migration_records_merge_and_preserve_the_browser_active_deck()
    {
        var scenario = await CreateMigrationScenario(
            CreateDeck("browser-deck", "Shared Deck", "same-commander-b", "same-commander-a"),
            CreateDeck("account-deck", "Shared Deck", "same-commander-a", "same-commander-b"));

        scenario.LibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("account-deck");
        scenario.LibraryState.Library.ActiveDeckId.Should().Be("account-deck");
        scenario.SyncState.Snapshot.MigrationConflicts.Should().BeEmpty();
        scenario.SyncState.Snapshot.MigrationRecords.Should().ContainSingle()
            .Which.Should().Be(new AccountDeckMigrationRecord(
                "browser-deck",
                "account-deck",
                AccountDeckMigrationRecordStatus.Acknowledged,
                null));
        scenario.Api.Library.Decks.Should().ContainSingle()
            .Which.RevisionNumber.Should().Be(1);
        scenario.Api.Library.ActiveImportedDeckId.Should().Be("account-deck");
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Retry_merges_identical_normalized_decks_and_maps_the_active_record_id()
    {
        var scenario = await CreateMigrationScenario(
            CreateDeck("browser-deck", "Shared Deck", "same-commander"),
            CreateDeck("account-deck", "Shared Deck", "account-commander"));
        scenario.Api.SetLibrary(CreateLibrary(
            2,
            null,
            CreateAccountDeck(CreateDeck("account-deck", "Shared Deck", "same-commander"), 2)));

        await scenario.LibraryState.ResolveMigrationConflictAsync(
            "browser-deck",
            AccountDeckMigrationResolution.Retry);

        scenario.LibraryState.Library.Decks.Should().ContainSingle()
            .Which.ImportedDeckId.Should().Be("account-deck");
        scenario.LibraryState.Library.ActiveDeckId.Should().Be("account-deck");
        scenario.Api.Library.Decks.Should().ContainSingle()
            .Which.RevisionNumber.Should().Be(2);
        scenario.Api.Library.ActiveImportedDeckId.Should().Be("account-deck");
        scenario.SyncState.Snapshot.MigrationConflicts.Should().BeEmpty();
        scenario.SyncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
    }

    [Fact]
    public async Task Conflict_choices_rebase_browser_edits_or_accept_the_latest_account_copy()
    {
        var storage = new MemoryLocalStorageStringStore();
        var originalDeck = CreateDeck("deck-1", "Atraxa Blink");
        var api = new StubAccountDeckApiClient(CreateLibrary(
            1,
            "deck-1",
            CreateAccountDeck(originalDeck, 1)));
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        await syncState.SetAccountAsync(Guid.NewGuid());
        await syncState.RefreshLatestAsync();

        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            "deck-1",
            [originalDeck],
            Now));
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();

        await libraryState.UpdateDeckAsync(CreateDeck("deck-1", "Browser update"));
        api.SetLibrary(CreateLibrary(
            2,
            "deck-1",
            CreateAccountDeck(CreateDeck("deck-1", "Device B update"), 2)));

        await syncState.SyncPendingAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Conflict);
        syncState.Snapshot.PendingBatches.Should().ContainSingle();
        api.Library.Decks.Single().Deck.Name.Should().Be("Device B update");
        var mutationRequestsBeforeBrowserChoice = api.MutationRequests;

        await libraryState.ResolveSyncConflictAsync(AccountDeckSyncConflictResolution.KeepBrowserLibrary);

        libraryState.Library.Decks.Single().Name.Should().Be("Browser update");
        api.Library.Decks.Single().Deck.Name.Should().Be("Browser update");
        api.Library.Decks.Single().RevisionNumber.Should().Be(3);
        api.MutationRequests.Should().Be(mutationRequestsBeforeBrowserChoice + 1);
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
        syncState.Snapshot.PendingBatches.Should().BeEmpty();

        await libraryState.UpdateDeckAsync(CreateDeck("deck-1", "Browser stale update"));
        api.SetLibrary(CreateLibrary(
            4,
            "deck-1",
            CreateAccountDeck(CreateDeck("deck-1", "Device C update"), 4)));
        await syncState.SyncPendingAsync();

        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Conflict);
        api.Library.Decks.Single().Deck.Name.Should().Be("Device C update");
        var mutationRequestsBeforeAccountChoice = api.MutationRequests;

        await libraryState.ResolveSyncConflictAsync(AccountDeckSyncConflictResolution.UseAccountLibrary);

        libraryState.Library.Decks.Single().Name.Should().Be("Device C update");
        api.Library.Decks.Single().Deck.Name.Should().Be("Device C update");
        api.MutationRequests.Should().Be(mutationRequestsBeforeAccountChoice);
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.Synchronized);
        syncState.Snapshot.PendingBatches.Should().BeEmpty();
        syncState.Snapshot.Conflict.Should().BeNull();
    }

    private static AccountDeckLibraryContract CreateLibrary() =>
        new()
        {
            RevisionNumber = 0,
            ActiveImportedDeckId = null,
            UpdatedAtUtc = Now,
            Decks = [],
        };

    private static AccountDeckLibraryContract CreateLibrary(
        long revisionNumber,
        string? activeImportedDeckId,
        params AccountDeckRecordContract[] decks) =>
        new()
        {
            RevisionNumber = revisionNumber,
            ActiveImportedDeckId = activeImportedDeckId,
            UpdatedAtUtc = Now,
            Decks = decks,
        };

    private static AccountDeckRecordContract CreateAccountDeck(ImportedDeckRecord deck, long revisionNumber) =>
        new()
        {
            Deck = deck.ToContract(),
            RevisionNumber = revisionNumber,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now,
        };

    private static async Task<MigrationScenario> CreateMigrationScenario(
        ImportedDeckRecord browserDeck,
        ImportedDeckRecord accountDeck,
        params ImportedDeckRecord[] additionalAccountDecks)
    {
        var accountDecks = new[] { accountDeck }.Concat(additionalAccountDecks).ToArray();
        return await CreateMigrationScenario(
            [browserDeck],
            accountDecks,
            browserDeck.ImportedDeckId);
    }

    private static async Task<MigrationScenario> CreateMigrationScenario(
        IReadOnlyList<ImportedDeckRecord> browserDecks,
        IReadOnlyList<ImportedDeckRecord> accountDecks,
        string? activeDeckId,
        int? failMutationRequestNumber = null)
    {
        var storage = new MemoryLocalStorageStringStore();
        var libraryStore = new ImportedDeckLibraryStore(
            storage,
            new ImportedDeckLibrarySerializer(),
            TimeProvider.System);
        await libraryStore.SaveAsync(new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            activeDeckId,
            browserDecks,
            Now));

        var accountDeckRecords = accountDecks
            .Select(static (deck, index) => CreateAccountDeck(deck, index + 1))
            .ToArray();
        var api = new StubAccountDeckApiClient(CreateLibrary(accountDeckRecords.Length, null, accountDeckRecords));
        api.FailMutationRequestNumber = failMutationRequestNumber;
        var syncState = new AccountDeckSyncState(new AccountDeckSyncStore(storage), api);
        var libraryState = new ImportedDeckLibraryState(libraryStore, TimeProvider.System, syncState);
        await libraryState.HydrateAsync();
        await libraryState.ConnectAccountAsync(Guid.NewGuid());

        return new MigrationScenario(storage, api, syncState, libraryState);
    }

    private static ImportedDeckRecord CreateDeck(string id, string name, params string[] commanderCardIds) =>
        ImportedDeckRecord.FromContract(new ImportedDeckRecordContract
        {
            ImportedDeckId = id,
            Name = name,
            SourceFormatId = "manual-text",
            ImportedAtUtc = Now,
            NormalizedDeck = new PortableDeckSnapshotContract
            {
                DeckName = name,
                CommanderCardIds = commanderCardIds,
                ImportedCardCount = commanderCardIds.Length,
                HasUnresolvedLines = false,
                Entries = [],
                Sections = [],
            },
            Diagnostics = [],
        });

    private sealed record MigrationScenario(
        MemoryLocalStorageStringStore Storage,
        StubAccountDeckApiClient Api,
        AccountDeckSyncState SyncState,
        ImportedDeckLibraryState LibraryState);

    private sealed class MemoryLocalStorageStringStore : ILocalStorageStringStore
    {
        private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

        public bool FailWrites { get; set; }

        public ValueTask<string?> GetItemAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(values.GetValueOrDefault(key));
        }

        public ValueTask SetItemAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailWrites)
            {
                throw new InvalidOperationException("The test storage is full.");
            }

            values[key] = value;
            return ValueTask.CompletedTask;
        }

        public ValueTask RemoveItemAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            values.Remove(key);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubAccountDeckApiClient(AccountDeckLibraryContract library) : IAccountDeckApiClient
    {
        public AccountDeckLibraryContract Library { get; private set; } = library;

        public bool FailMutationRequests { get; set; }

        public bool FailLibraryRequests { get; set; }

        public int? FailMutationRequestNumber { get; set; }

        public int MutationRequests { get; private set; }

        public void SetLibrary(AccountDeckLibraryContract library)
        {
            Library = library;
        }

        public Task<AccountDeckLibraryContract> LoadLibraryAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FailLibraryRequests)
            {
                return Task.FromException<AccountDeckLibraryContract>(
                    new HttpRequestException("The account API is offline."));
            }

            return Task.FromResult(Library);
        }

        public Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
            AccountDeckMutationBatchRequestContract batch,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MutationRequests++;
            if (FailMutationRequests || MutationRequests == FailMutationRequestNumber)
            {
                return Task.FromException<AccountDeckMutationBatchResponseContract>(
                    new HttpRequestException("The account API is offline."));
            }

            var initialLibraryRevision = Library.RevisionNumber;
            var decks = Library.Decks.ToList();
            var activeDeckId = Library.ActiveImportedDeckId;
            var libraryRevision = Library.RevisionNumber;
            var results = new List<AccountDeckMutationResultContract>();

            for (var index = 0; index < batch.Mutations.Count; index++)
            {
                var status = AccountDeckMutationStatuses.Applied;
                AccountDeckRecordContract? currentDeck = null;
                switch (batch.Mutations[index])
                {
                    case SaveAccountDeckMutationContract save:
                    {
                        var deckIndex = decks.FindIndex(candidate => string.Equals(
                            candidate.Deck.ImportedDeckId,
                            save.Request.Deck.ImportedDeckId,
                            StringComparison.OrdinalIgnoreCase));
                        var existing = deckIndex < 0 ? null : decks[deckIndex];
                        var actualRevision = existing?.RevisionNumber ?? 0;
                        if (save.Request.ExpectedRevisionNumber != actualRevision)
                        {
                            status = existing is null
                                ? AccountDeckMutationStatuses.NotFound
                                : AccountDeckMutationStatuses.Conflict;
                            currentDeck = existing;
                            break;
                        }

                        var record = new AccountDeckRecordContract
                        {
                            Deck = save.Request.Deck,
                            RevisionNumber = actualRevision + 1,
                            CreatedAtUtc = existing?.CreatedAtUtc ?? Now,
                            UpdatedAtUtc = Now,
                        };
                        if (deckIndex < 0)
                        {
                            decks.Add(record);
                        }
                        else
                        {
                            decks[deckIndex] = record;
                        }

                        libraryRevision++;
                        break;
                    }
                    case RemoveAccountDeckMutationContract remove:
                    {
                        var deckIndex = decks.FindIndex(candidate => string.Equals(
                            candidate.Deck.ImportedDeckId,
                            remove.Request.ImportedDeckId,
                            StringComparison.OrdinalIgnoreCase));
                        var existing = deckIndex < 0 ? null : decks[deckIndex];
                        if (existing is null)
                        {
                            status = AccountDeckMutationStatuses.NotFound;
                            break;
                        }

                        if (existing.RevisionNumber != remove.Request.ExpectedRevisionNumber)
                        {
                            status = AccountDeckMutationStatuses.Conflict;
                            currentDeck = existing;
                            break;
                        }

                        decks.RemoveAt(deckIndex);
                        if (string.Equals(activeDeckId, remove.Request.ImportedDeckId, StringComparison.OrdinalIgnoreCase))
                        {
                            activeDeckId = null;
                        }

                        libraryRevision++;
                        break;
                    }
                    case SetActiveAccountDeckMutationContract active:
                    {
                        if (active.Request.ExpectedLibraryRevisionNumber != initialLibraryRevision)
                        {
                            status = AccountDeckMutationStatuses.Conflict;
                            break;
                        }

                        if (active.Request.ActiveImportedDeckId is { } selectedId
                            && !decks.Any(candidate => string.Equals(
                                candidate.Deck.ImportedDeckId,
                                selectedId,
                                StringComparison.OrdinalIgnoreCase)))
                        {
                            status = AccountDeckMutationStatuses.NotFound;
                            break;
                        }

                        if (!string.Equals(activeDeckId, active.Request.ActiveImportedDeckId, StringComparison.OrdinalIgnoreCase))
                        {
                            activeDeckId = active.Request.ActiveImportedDeckId;
                            libraryRevision++;
                        }
                        else
                        {
                            status = AccountDeckMutationStatuses.Unchanged;
                        }

                        break;
                    }
                }

                results.Add(new AccountDeckMutationResultContract
                {
                    MutationIndex = index,
                    Status = status,
                    CurrentDeck = currentDeck,
                });
            }

            Library = new AccountDeckLibraryContract
            {
                RevisionNumber = libraryRevision,
                ActiveImportedDeckId = activeDeckId,
                UpdatedAtUtc = Now,
                Decks = decks,
            };
            return Task.FromResult(new AccountDeckMutationBatchResponseContract
            {
                Library = Library,
                Results = results,
            });
        }
    }
}
