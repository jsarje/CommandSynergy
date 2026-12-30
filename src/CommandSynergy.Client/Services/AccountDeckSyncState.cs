using System.Net.Http;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Decks.Portability;
using Microsoft.JSInterop;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Coordinates browser synchronization state and account API effects.
/// </summary>
public sealed class AccountDeckSyncState(
    IAccountDeckSyncStore store,
    IAccountDeckApiClient apiClient) : IAccountDeckSyncState
{
    private readonly SemaphoreSlim stateGate = new(1, 1);
    private readonly SemaphoreSlim syncGate = new(1, 1);
    private AccountDeckSyncDocument snapshot = AccountDeckSyncDocument.Empty;
    private bool isHydrated;

    /// <inheritdoc />
    public AccountDeckSyncDocument Snapshot => snapshot;

    /// <inheritdoc />
    public async Task HydrateAsync(CancellationToken cancellationToken = default)
    {
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SetAccountAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            snapshot = AccountDeckSyncReducer.SetAccount(snapshot, accountId);
            await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task DisconnectAccountAsync(CancellationToken cancellationToken = default)
    {
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            var nextSnapshot = AccountDeckSyncReducer.DisconnectAccount(snapshot);
            try
            {
                await store.SaveAsync(nextSnapshot, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException
                    or IOException
                    or JSException)
            {
                throw new AccountDeckRecoveryException(exception);
            }

            snapshot = nextSnapshot;
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task QueueMigrationAsync(
        ImportedDeckLibraryDocument browserLibrary,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(browserLibrary);

        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            snapshot = AccountDeckSyncReducer.QueueMigration(snapshot, browserLibrary);
            await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task RefreshLatestAsync(CancellationToken cancellationToken = default)
    {
        Guid? accountId;
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            accountId = snapshot.AccountId;
        }
        finally
        {
            stateGate.Release();
        }

        if (accountId is null)
        {
            return;
        }

        AccountDeckLibraryContract library;
        try
        {
            library = await apiClient.LoadLibraryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            await RecordRequestFailureAsync(
                accountId.Value,
                exception.Message,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (snapshot.AccountId == accountId)
            {
                snapshot = AccountDeckSyncReducer.LibraryLoaded(snapshot, library);
                await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task QueueLocalChangesAsync(
        ImportedDeckLibraryDocument previousLibrary,
        ImportedDeckLibraryDocument nextLibrary,
        CancellationToken cancellationToken = default,
        string? migrationBrowserImportedDeckId = null)
    {
        ArgumentNullException.ThrowIfNull(previousLibrary);
        ArgumentNullException.ThrowIfNull(nextLibrary);

        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            var batch = AccountDeckSyncReducer.CreateLocalChangesBatch(snapshot, previousLibrary, nextLibrary);
            if (batch is null)
            {
                if (migrationBrowserImportedDeckId is not null)
                {
                    throw new InvalidOperationException("A migration resolution must queue a deck save.");
                }

                return;
            }

            var nextSnapshot = AccountDeckSyncReducer.Queue(snapshot, batch);
            if (migrationBrowserImportedDeckId is not null)
            {
                nextSnapshot = AccountDeckSyncReducer.MigrationMutationQueued(
                    nextSnapshot,
                    batch,
                    migrationBrowserImportedDeckId);
            }

            snapshot = nextSnapshot;
            await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task ResolveConflictAsync(
        AccountDeckSyncConflictResolution resolution,
        ImportedDeckLibraryDocument browserLibrary,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(browserLibrary);

        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
            snapshot = AccountDeckSyncReducer.ResolveConflict(snapshot, resolution, browserLibrary);
            await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            stateGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SyncPendingAsync(CancellationToken cancellationToken = default)
    {
        await syncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool needsInitialLibraryLoad;
            await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
                needsInitialLibraryLoad = snapshot.AccountId is not null
                    && snapshot.LatestSynchronizedLibrary is null;
            }
            finally
            {
                stateGate.Release();
            }

            if (needsInitialLibraryLoad)
            {
                await RefreshLatestAsync(cancellationToken).ConfigureAwait(false);
            }

            while (true)
            {
                Guid? accountId;
                AccountDeckMutationBatchRequestContract? batch;
                await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
                    accountId = snapshot.AccountId;
                    batch = snapshot.Conflict is null && snapshot.LatestSynchronizedLibrary is not null
                        ? snapshot.PendingBatches.FirstOrDefault()
                        : null;
                }
                finally
                {
                    stateGate.Release();
                }

                if (accountId is null || batch is null)
                {
                    return;
                }

                AccountDeckMutationBatchResponseContract response;
                try
                {
                    response = await apiClient.ApplyMutationsAsync(batch, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException exception)
                {
                    await RecordRequestFailureAsync(
                        accountId.Value,
                        batch,
                        exception.Message,
                        cancellationToken).ConfigureAwait(false);
                    return;
                }

                await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (snapshot.AccountId != accountId
                        || !snapshot.PendingBatches.Any(pending => pending.MutationId == batch.MutationId))
                    {
                        continue;
                    }

                    snapshot = AccountDeckSyncReducer.MutationResponseReceived(snapshot, batch, response);
                    await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
                    if (snapshot.Conflict is not null)
                    {
                        return;
                    }
                }
                finally
                {
                    stateGate.Release();
                }
            }
        }
        finally
        {
            syncGate.Release();
        }
    }

    private async Task EnsureHydratedAsync(CancellationToken cancellationToken)
    {
        if (isHydrated)
        {
            return;
        }

        snapshot = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        isHydrated = true;
    }

    private async Task RecordRequestFailureAsync(
        Guid accountId,
        AccountDeckMutationBatchRequestContract batch,
        string error,
        CancellationToken cancellationToken)
    {
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (snapshot.AccountId == accountId)
            {
                snapshot = AccountDeckSyncReducer.RequestFailed(snapshot, batch, error);
                await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            stateGate.Release();
        }
    }

    private async Task RecordRequestFailureAsync(
        Guid accountId,
        string error,
        CancellationToken cancellationToken)
    {
        await stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (snapshot.AccountId == accountId)
            {
                snapshot = AccountDeckSyncReducer.RequestFailed(snapshot, error);
                await store.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            stateGate.Release();
        }
    }
}
