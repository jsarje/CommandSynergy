using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Decks;
using CommandSynergy.Application.Decks.Portability;
using CommandSynergy.Client.Services;
using CommandSynergy.Domain.Cards;
using System.Globalization;
using Microsoft.JSInterop;

namespace CommandSynergy.Components.Decks;

/// <summary>
/// Owns the interactive workspace state and keeps it synchronized with server validation and analysis.
/// </summary>
public sealed class DeckWorkspaceViewModel : IDisposable
{
    /// <summary>
    /// The fixed pile used for the selected commander.
    /// </summary>
    public const string CommandZonePileId = "command-zone";

    /// <summary>
    /// The default pile used for cards without an explicit assignment.
    /// </summary>
    public const string MainboardPileId = "mainboard";

    private const string WorkspaceDeckSourceFormatId = "workspace";

    private const string DefaultUnsavedDeckName = "Untitled Deck";

    // Commander rules explicitly exempt these names from the singleton limit.
    private static readonly HashSet<string> MultipleCopyCardNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Dragon's Approach",
        "Hare Apparent",
        "Nazgûl",
        "Persistent Petitioners",
        "Rat Colony",
        "Relentless Rats",
        "Seven Dwarves",
        "Shadowborn Apostle",
        "Slime Against Humanity",
        "Templar Knight",
    };

    private readonly IDeckWorkspaceStateFactory stateFactory;
    private readonly ICardSearchIndexClient cardSearchIndexClient;
    private readonly IDeckWorkspaceClient deckWorkspaceClient;
    private readonly IImportedDeckLibraryState importedDeckLibraryState;
    private readonly IAccountAuthenticationApiClient? accountAuthenticationApiClient;
    private readonly List<PileDefinitionContract> piles = [];
    private readonly List<DeckEntryState> entries = [];
    private readonly Dictionary<string, WorkspaceCardView> knownCards = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> seenSuggestedCardIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<FormatOptionView> supportedImportFormats;
    private readonly IReadOnlyList<FormatOptionView> supportedExportFormats;
    private readonly IReadOnlyList<FormatOptionView> suggestionTypeOptions;
    private bool hasRequestedSuggestions;
    private bool useTargetedSuggestionFilters;
    private ImportedDeckRecord? pendingImportedDeck;
    private CancellationTokenSource? refreshCancellationTokenSource;

    /// <summary>
    /// Creates a workspace state coordinator.
    /// </summary>
    public DeckWorkspaceViewModel(
        IDeckWorkspaceStateFactory stateFactory,
        ICardSearchIndexClient cardSearchIndexClient,
        IDeckWorkspaceClient deckWorkspaceClient,
        IImportedDeckLibraryState importedDeckLibraryState,
        IAccountAuthenticationApiClient? accountAuthenticationApiClient = null)
    {
        this.stateFactory = stateFactory;
        this.cardSearchIndexClient = cardSearchIndexClient;
        this.deckWorkspaceClient = deckWorkspaceClient;
        this.importedDeckLibraryState = importedDeckLibraryState;
        this.accountAuthenticationApiClient = accountAuthenticationApiClient;
        State = stateFactory.CreateLoading();
        Piles = Array.Empty<PileDefinitionContract>();
        Cards = Array.Empty<WorkspaceCardView>();
        SearchResults = Array.Empty<WorkspaceCardView>();
        supportedImportFormats =
        [
            new FormatOptionView("", "Auto-detect"),
            new FormatOptionView("moxfield-text", "Moxfield Text"),
            new FormatOptionView("manabox-text", "ManaBox Text"),
            new FormatOptionView("generic-plaintext", "Generic Plaintext"),
        ];
        supportedExportFormats = supportedImportFormats.Where(static option => !string.IsNullOrWhiteSpace(option.Value)).ToArray();
        suggestionTypeOptions =
        [
            new FormatOptionView("", "Any type"),
            new FormatOptionView("Creature", "Creature"),
            new FormatOptionView("Artifact", "Artifact"),
            new FormatOptionView("Enchantment", "Enchantment"),
            new FormatOptionView("Instant", "Instant"),
            new FormatOptionView("Sorcery", "Sorcery"),
            new FormatOptionView("Planeswalker", "Planeswalker"),
            new FormatOptionView("Land", "Land"),
        ];
    }

    /// <summary>
    /// Gets the current workspace lifecycle state.
    /// </summary>
    public DeckWorkspaceState State { get; private set; }

    /// <summary>
    /// Gets the current passwordless account-access state.
    /// </summary>
    public AccountAccessState AccountAccessState { get; private set; } =
        new AccountAccessState.CheckingSession();

    public event Action? AccountLibraryStateChanged;

    public bool IsLoadingAccountLibrary { get; private set; }

    public AccountDeckSyncDocument AccountDeckSyncSnapshot => importedDeckLibraryState.AccountSyncSnapshot;

    /// <summary>
    /// Gets the latest server-owned analysis result.
    /// </summary>
    public DeckAnalysisResponseContract? Analysis { get; private set; }

    /// <summary>
    /// Gets the current search query text.
    /// </summary>
    public string SearchQuery { get; private set; } = string.Empty;

    /// <summary>
    /// Gets whether the workspace is performing a server-backed operation.
    /// </summary>
    public bool IsBusy { get; private set; }

    /// <summary>
    /// Gets whether validation and analysis are currently being recomputed.
    /// </summary>
    public bool IsRefreshingInsights { get; private set; }

    /// <summary>
    /// Gets or sets whether the workspace is currently auto-opening the last selected deck.
    /// This is used to surface a restore/loading UI while the saved deck is being opened and prepared.
    /// </summary>
    public bool IsAutoOpeningDeck { get; set; }

    /// <summary>
    /// Gets the available workspace piles.
    /// </summary>
    public IReadOnlyList<PileDefinitionContract> Piles { get; private set; }

    /// <summary>
    /// Gets the cards currently present in the workspace.
    /// </summary>
    public IReadOnlyList<WorkspaceCardView> Cards { get; private set; }

    /// <summary>
    /// Gets the current search results.
    /// </summary>
    public IReadOnlyList<WorkspaceCardView> SearchResults { get; private set; }

    /// <summary>
    /// Gets the currently displayed recommendation candidates.
    /// </summary>
    public IReadOnlyList<DeckSuggestionView> SuggestedCards { get; private set; } = Array.Empty<DeckSuggestionView>();

    /// <summary>
    /// Gets whether deck suggestions are being refreshed.
    /// </summary>
    public bool IsRefreshingSuggestions { get; private set; }

    /// <summary>
    /// Gets the latest deck-suggestion status message when available.
    /// </summary>
    public string? SuggestionsStatusMessage { get; private set; }

    public bool IsHydratingLibrary => importedDeckLibraryState.IsHydrating;

    public string? LibraryRecoveryMessage => importedDeckLibraryState.RecoveryMessage;

    public IReadOnlyList<ImportedDeckRecord> ImportedDecks => importedDeckLibraryState.Library.Decks;

    public string? ActiveImportedDeckId => importedDeckLibraryState.Library.ActiveDeckId;

    public bool IsWorkspaceLinkedToSavedDeck => !string.IsNullOrWhiteSpace(ActiveImportedDeckId);

    public string? ActiveWorkspaceDeckName => IsWorkspaceLinkedToSavedDeck
        ? ImportedDecks.FirstOrDefault(deck => string.Equals(deck.ImportedDeckId, ActiveImportedDeckId, StringComparison.OrdinalIgnoreCase))?.Name
        : null;

    public IReadOnlyList<ImportDiagnostic> ActiveImportedDeckDiagnostics =>
        ImportedDecks.FirstOrDefault(deck => string.Equals(deck.ImportedDeckId, ActiveImportedDeckId, StringComparison.OrdinalIgnoreCase))?.Diagnostics
        ?? Array.Empty<ImportDiagnostic>();

    public IReadOnlyList<FormatOptionView> SupportedImportFormats => supportedImportFormats;

    public IReadOnlyList<FormatOptionView> SupportedExportFormats => supportedExportFormats;

    public IReadOnlyList<FormatOptionView> SuggestionTypeOptions => suggestionTypeOptions;

    public string SuggestionCardTypeFilter { get; private set; } = string.Empty;

    public int? SuggestionManaValueFilter { get; private set; }

    public decimal? SuggestionBudgetEurFilter { get; private set; }

    public IReadOnlyList<string> SuggestionColorIdentityFilter { get; private set; } = Array.Empty<string>();

    public string ImportDocumentText { get; private set; } = string.Empty;

    public string? SelectedImportFormatId { get; private set; } = string.Empty;

    public string SelectedExportFormatId { get; private set; } = "moxfield-text";

    public string? ImportStatusMessage { get; private set; }

    public string NewDeckName { get; private set; } = string.Empty;

    public string LinkedDeckName { get; private set; } = string.Empty;

    public string? LinkedDeckStatusMessage { get; private set; }

    public bool LinkedDeckStatusHasError { get; private set; }

    public bool CanSaveNewDeck => !IsWorkspaceLinkedToSavedDeck && Cards.Count > 0;

    public bool CanRenameLinkedDeck => IsWorkspaceLinkedToSavedDeck && !string.IsNullOrWhiteSpace(LinkedDeckName);

    public bool HasPendingDuplicateImport => pendingImportedDeck is not null;

    public string? PendingDuplicateImportName => pendingImportedDeck?.Name;

    public string? PendingDuplicateImportTargetName => pendingImportedDeck is null
        ? null
        : ImportedDeckDuplicateResolver.GetNextAvailableCopyName(
            pendingImportedDeck.Name,
            ImportedDecks.Select(static deck => deck.Name));

    public string? ExportStatusMessage { get; private set; }

    public ExportPreviewContract? ExportPreview { get; private set; }

    /// <summary>
    /// Initializes the default workspace piles and empty state.
    /// </summary>
    public Task InitializeAsync()
    {
        if (piles.Count == 0)
        {
            EnsureDefaultWorkspacePiles();
        }

        Piles = piles.OrderBy(static pile => pile.SortOrder).ToArray();
        RefreshDerivedCards();
        State = stateFactory.CreateEmpty("Choose a commander to activate validation and synergy analysis.");
        return Task.CompletedTask;
    }

    public async Task HydrateImportedDeckLibraryAsync()
    {
        await importedDeckLibraryState.HydrateAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the browser's account session and connects the local library when signed in.
    /// </summary>
    public async Task InitializeAccountAccessAsync(CancellationToken cancellationToken = default)
    {
        AccountAccessState = new AccountAccessState.CheckingSession();
        AccountSessionContract? session;
        try
        {
            session = await GetAccountAuthenticationClient()
                .GetCurrentSessionAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AccountAuthenticationApiException exception)
        {
            AccountAccessState = new AccountAccessState.EmailEntry(
                string.Empty,
                CreateAccountAccessNotice(exception));
            return;
        }

        if (session is null)
        {
            try
            {
                await importedDeckLibraryState.DisconnectAccountAsync(cancellationToken).ConfigureAwait(false);
                AccountAccessState = new AccountAccessState.EmailEntry(string.Empty);
            }
            catch (AccountDeckRecoveryException)
            {
                AccountAccessState = new AccountAccessState.EmailEntry(
                    string.Empty,
                    new AccountAccessNotice(
                        "This browser could not safely save unsent changes for recovery. Your local deck library remains unchanged.",
                        AccountAccessNoticeKind.Error));
            }

            return;
        }

        AccountAccessState = new AccountAccessState.SignedIn(session);
        await ConnectAccountAsync(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Requests an email sign-in code and moves the account panel into its matching state.
    /// </summary>
    public async Task RequestEmailOtpAsync(string email, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        var submittedEmail = email.Trim();
        AccountAccessState = new AccountAccessState.RequestingCode(submittedEmail);

        try
        {
            var response = await GetAccountAuthenticationClient()
                .RequestEmailOtpAsync(submittedEmail, cancellationToken)
                .ConfigureAwait(false);
            if (response.Status == EmailOtpRequestStatuses.PendingVerification
                && response.ChallengeId is { } challengeId)
            {
                AccountAccessState = new AccountAccessState.CodeEntry(
                    submittedEmail,
                    challengeId,
                    response.ExpiresAtUtc,
                    new AccountAccessNotice(
                        "If this address can receive email, a sign-in code is on its way.",
                        AccountAccessNoticeKind.Information));
                return;
            }

            if (response.Status == EmailOtpRequestStatuses.Retry)
            {
                var retryMessage = response.RetryAfterUtc is { } retryAfterUtc
                    ? $"Please wait until {retryAfterUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)} to request another code."
                    : "Please wait before requesting another sign-in code.";
                AccountAccessState = new AccountAccessState.EmailEntry(
                    submittedEmail,
                    new AccountAccessNotice(retryMessage, AccountAccessNoticeKind.Information));
                return;
            }

            throw new AccountAuthenticationApiException(AccountAuthenticationFailure.InvalidResponse);
        }
        catch (AccountAuthenticationApiException exception)
        {
            AccountAccessState = new AccountAccessState.EmailEntry(
                submittedEmail,
                CreateAccountAccessNotice(exception));
        }
    }

    /// <summary>
    /// Verifies the active email challenge and connects the browser library on success.
    /// </summary>
    public async Task VerifyEmailOtpAsync(string code, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (AccountAccessState is not AccountAccessState.CodeEntry codeEntry)
        {
            throw new InvalidOperationException("Request an email sign-in code before verifying it.");
        }

        AccountAccessState = new AccountAccessState.VerifyingCode(
            codeEntry.Email,
            codeEntry.ChallengeId,
            codeEntry.ExpiresAtUtc);
        try
        {
            var session = await GetAccountAuthenticationClient()
                .VerifyEmailOtpAsync(
                    codeEntry.ChallengeId,
                    codeEntry.Email,
                    code.Trim(),
                    cancellationToken)
                .ConfigureAwait(false);
            AccountAccessState = new AccountAccessState.SignedIn(session);
            await ConnectAccountAsync(session, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountAuthenticationApiException exception)
        {
            AccountAccessState = new AccountAccessState.CodeEntry(
                codeEntry.Email,
                codeEntry.ChallengeId,
                codeEntry.ExpiresAtUtc,
                CreateAccountAccessNotice(exception));
        }
    }

    /// <summary>
    /// Returns to email entry without retaining the one-time code.
    /// </summary>
    public Task UseDifferentEmailAsync()
    {
        var email = AccountAccessState switch
        {
            AccountAccessState.CodeEntry codeEntry => codeEntry.Email,
            AccountAccessState.VerifyingCode verifyingCode => verifyingCode.Email,
            _ => string.Empty,
        };
        AccountAccessState = new AccountAccessState.EmailEntry(email);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Revokes the browser session while preserving local deck data and unsent account work.
    /// </summary>
    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        if (AccountAccessState is not AccountAccessState.SignedIn signedIn)
        {
            throw new InvalidOperationException("Sign out requires an authenticated account session.");
        }

        AccountAccessState = new AccountAccessState.SigningOut(signedIn.Session);
        try
        {
            var response = await GetAccountAuthenticationClient()
                .SignOutAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!response.ClearAccountScopedCache
                || !response.PreserveLocalDeckLibrary
                || !response.PreserveUnsentMutations)
            {
                throw new AccountAuthenticationApiException(AccountAuthenticationFailure.InvalidResponse);
            }

            await importedDeckLibraryState.DisconnectAccountAsync(cancellationToken).ConfigureAwait(false);
            AccountAccessState = new AccountAccessState.EmailEntry(
                signedIn.Session.Account.Email,
                new AccountAccessNotice(
                    "Signed out. Your local deck library and unsent changes remain on this browser.",
                    AccountAccessNoticeKind.Information));
        }
        catch (AccountAuthenticationApiException exception)
        {
            AccountAccessState = new AccountAccessState.SignedIn(
                signedIn.Session,
                CreateAccountAccessNotice(exception));
        }
        catch (AccountDeckRecoveryException)
        {
            AccountAccessState = new AccountAccessState.EmailEntry(
                signedIn.Session.Account.Email,
                new AccountAccessNotice(
                    "You are signed out, but this browser could not safely save unsent changes for recovery. Your local deck library remains unchanged.",
                    AccountAccessNoticeKind.Error));
        }
    }

    public async Task RetryAccountLibrarySyncAsync(CancellationToken cancellationToken = default)
    {
        EnsureConnectedAccountSession();
        await RunAccountLibraryOperationAsync(
            () => importedDeckLibraryState.RetryMigrationAsync(cancellationToken)).ConfigureAwait(false);
    }

    public async Task ResolveAccountSyncConflictAsync(
        AccountDeckSyncConflictResolution resolution,
        CancellationToken cancellationToken = default)
    {
        EnsureConnectedAccountSession();
        await RunAccountLibraryOperationAsync(
            () => importedDeckLibraryState.ResolveSyncConflictAsync(resolution, cancellationToken)).ConfigureAwait(false);
    }

    public async Task ResolveAccountMigrationConflictAsync(
        string browserImportedDeckId,
        AccountDeckMigrationResolution resolution,
        CancellationToken cancellationToken = default)
    {
        EnsureConnectedAccountSession();
        await RunAccountLibraryOperationAsync(
            () => importedDeckLibraryState.ResolveMigrationConflictAsync(
                browserImportedDeckId,
                resolution,
                cancellationToken)).ConfigureAwait(false);
    }

    private IAccountAuthenticationApiClient GetAccountAuthenticationClient() =>
        accountAuthenticationApiClient
        ?? throw new InvalidOperationException("Account authentication is not configured for this workspace.");

    private async Task ConnectAccountAsync(AccountSessionContract session, CancellationToken cancellationToken)
    {
        try
        {
            await RunAccountLibraryOperationAsync(
                () => importedDeckLibraryState.ConnectAccountAsync(
                    session.Account.AccountId,
                    cancellationToken)).ConfigureAwait(false);
        }
        catch (AccountDeckAccountMismatchException)
        {
            AccountAccessState = new AccountAccessState.SignedIn(
                session,
                new AccountAccessNotice(
                    "This browser has unsent deck changes for another account. Sign in with the account that owns them to recover those changes.",
                    AccountAccessNoticeKind.Error));
        }
    }

    private async Task RunAccountLibraryOperationAsync(Func<Task> operation)
    {
        IsLoadingAccountLibrary = true;
        AccountLibraryStateChanged?.Invoke();
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            IsLoadingAccountLibrary = false;
            AccountLibraryStateChanged?.Invoke();
        }
    }

    private void EnsureConnectedAccountSession()
    {
        if (AccountAccessState is not AccountAccessState.SignedIn signedIn
            || AccountDeckSyncSnapshot.AccountId != signedIn.Session.Account.AccountId)
        {
            throw new InvalidOperationException("An active account session is required to manage account deck synchronization.");
        }
    }

    private static AccountAccessNotice CreateAccountAccessNotice(
        AccountAuthenticationApiException exception) =>
        exception.Failure switch
        {
            AccountAuthenticationFailure.InvalidEmail => new AccountAccessNotice(
                "Enter a valid email address.",
                AccountAccessNoticeKind.Error),
            AccountAuthenticationFailure.InvalidCode => new AccountAccessNotice(
                "That code is not valid or has expired. Request a new one and try again.",
                AccountAccessNoticeKind.Error),
            AccountAuthenticationFailure.RateLimited => new AccountAccessNotice(
                "Too many attempts. Wait a bit before requesting another code.",
                AccountAccessNoticeKind.Error),
            AccountAuthenticationFailure.ServiceUnavailable => new AccountAccessNotice(
                "The sign-in service could not be reached. Check your connection and try again.",
                AccountAccessNoticeKind.Error),
            AccountAuthenticationFailure.InvalidResponse => new AccountAccessNotice(
                "The sign-in service returned an unexpected response. Try again.",
                AccountAccessNoticeKind.Error),
            _ => throw new ArgumentOutOfRangeException(nameof(exception)),
        };

    public Task UpdateImportDocumentTextAsync(string importDocumentText)
    {
        ImportDocumentText = importDocumentText;
        ImportStatusMessage = null;
        ClearPendingDuplicateImport();
        return Task.CompletedTask;
    }

    public Task UpdateImportFormatAsync(string? formatId)
    {
        SelectedImportFormatId = string.IsNullOrWhiteSpace(formatId) ? null : formatId;
        ClearPendingDuplicateImport();
        return Task.CompletedTask;
    }

    public Task UpdateNewDeckNameAsync(string deckName)
    {
        NewDeckName = deckName;
        ImportStatusMessage = null;
        return Task.CompletedTask;
    }

    public Task UpdateLinkedDeckNameAsync(string deckName)
    {
        LinkedDeckName = deckName;
        ClearLinkedDeckStatus();
        return Task.CompletedTask;
    }

    public async Task ImportDeckAsync(CancellationToken cancellationToken = default)
    {
        ImportStatusMessage = null;
        ExportPreview = null;
        ExportStatusMessage = null;
        ClearLinkedDeckStatus();
        ClearPendingDuplicateImport();

        try
        {
            var result = await deckWorkspaceClient.ImportAsync(new DeckImportRequestContract
            {
                RawDocumentText = ImportDocumentText,
                HintedFormatId = SelectedImportFormatId,
            }, cancellationToken).ConfigureAwait(false);

            var importedDeck = ImportedDeckRecord.FromContract(result.ImportedDeck);
            if (result.RequiresFormatConfirmation && string.IsNullOrWhiteSpace(SelectedImportFormatId))
            {
                ImportStatusMessage = $"Multiple formats matched. Choose one of: {string.Join(", ", result.CandidateFormatIds)}.";
                return;
            }

            var existingDeck = FindImportedDeckByName(importedDeck.Name);
            if (existingDeck is not null)
            {
                pendingImportedDeck = importedDeck;
                ImportStatusMessage = $"A deck named '{importedDeck.Name}' already exists. Update the saved deck or import a suffixed copy.";
                return;
            }

            await importedDeckLibraryState.SaveImportedDeckAsync(importedDeck, setActive: true, cancellationToken).ConfigureAwait(false);
            SyncLinkedDeckNameForActiveDeck();
            ImportStatusMessage = importedDeck.Diagnostics.Count == 0
                ? $"Imported '{importedDeck.Name}' and saved it locally."
                : $"Imported '{importedDeck.Name}' with {importedDeck.Diagnostics.Count} diagnostic(s).";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JSException exception)
        {
            ImportStatusMessage = $"Imported deck data could not be saved locally. {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ImportStatusMessage = exception.Message;
        }
    }

    public async Task UpdateExistingImportedDeckAsync(CancellationToken cancellationToken = default)
    {
        ClearLinkedDeckStatus();

        if (pendingImportedDeck is null)
        {
            ImportStatusMessage = "Import a deck before resolving a duplicate name.";
            return;
        }

        var importedDeck = pendingImportedDeck;
        var existingDeck = FindImportedDeckByName(importedDeck.Name);
        if (existingDeck is null)
        {
            await importedDeckLibraryState.SaveImportedDeckAsync(importedDeck, setActive: true, cancellationToken).ConfigureAwait(false);
            ClearPendingDuplicateImport();
            ImportStatusMessage = importedDeck.Diagnostics.Count == 0
                ? $"Imported '{importedDeck.Name}' and saved it locally."
                : $"Imported '{importedDeck.Name}' with {importedDeck.Diagnostics.Count} diagnostic(s).";
            return;
        }

        var updatedDeck = ImportedDeckDuplicateResolver.UpdateExisting(importedDeck, existingDeck);

        await importedDeckLibraryState.SaveImportedDeckAsync(updatedDeck, setActive: true, cancellationToken).ConfigureAwait(false);
        SyncLinkedDeckNameForActiveDeck();
        ClearPendingDuplicateImport();
        ImportStatusMessage = updatedDeck.Diagnostics.Count == 0
            ? $"Updated '{updatedDeck.Name}' from the latest import and kept it selected."
            : $"Updated '{updatedDeck.Name}' with {updatedDeck.Diagnostics.Count} diagnostic(s).";
    }

    public async Task ImportDuplicateAsNewDeckAsync(CancellationToken cancellationToken = default)
    {
        ClearLinkedDeckStatus();

        if (pendingImportedDeck is null)
        {
            ImportStatusMessage = "Import a deck before resolving a duplicate name.";
            return;
        }

        var importedDeck = pendingImportedDeck;
        var renamedDeck = ImportedDeckDuplicateResolver.KeepSeparateCopy(
            importedDeck,
            ImportedDecks.Select(static deck => deck.Name));

        await importedDeckLibraryState.SaveImportedDeckAsync(renamedDeck, setActive: true, cancellationToken).ConfigureAwait(false);
        SyncLinkedDeckNameForActiveDeck();
        ClearPendingDuplicateImport();
        ImportStatusMessage = renamedDeck.Diagnostics.Count == 0
            ? $"Imported '{renamedDeck.Name}' as a new saved deck."
            : $"Imported '{renamedDeck.Name}' with {renamedDeck.Diagnostics.Count} diagnostic(s).";
    }

    public async Task SelectImportedDeckAsync(string deckId)
    {
        await importedDeckLibraryState.SetActiveDeckAsync(deckId).ConfigureAwait(false);
        SyncLinkedDeckNameForActiveDeck();
        ClearLinkedDeckStatus();
    }

    /// <summary>
    /// Deletes an imported deck from the local browser library.
    /// </summary>
    public async Task DeleteImportedDeckAsync(string deckId, CancellationToken cancellationToken = default)
    {
        var deck = ImportedDecks.FirstOrDefault(candidate => string.Equals(candidate.ImportedDeckId, deckId, StringComparison.OrdinalIgnoreCase));
        if (deck is null)
        {
            ImportStatusMessage = "Choose an imported deck before deleting it.";
            return;
        }

        ClearPendingDuplicateImport();
        await importedDeckLibraryState.RemoveImportedDeckAsync(deckId, cancellationToken).ConfigureAwait(false);
        ImportStatusMessage = $"Deleted '{deck.Name}' from the local library.";
    }

    public async Task OpenActiveImportedDeckAsync()
    {
        ClearLinkedDeckStatus();

        var deck = ImportedDecks.FirstOrDefault(candidate => string.Equals(candidate.ImportedDeckId, ActiveImportedDeckId, StringComparison.OrdinalIgnoreCase));
        if (deck is null)
        {
            ImportStatusMessage = "Choose an imported deck before opening a workspace copy.";
            return;
        }

        var snapshot = deckWorkspaceClient.CreateWorkingCopy(deck.NormalizedDeck, deck.ImportedDeckId, deck.Name);
        LoadSnapshotIntoWorkspace(snapshot, deck.NormalizedDeck);
        NewDeckName = string.Empty;
        LinkedDeckName = deck.Name;
        ResetSuggestionSession(clearFilters: false);
        await RefreshInsightsAsync(CancellationToken.None).ConfigureAwait(false);
        ImportStatusMessage = $"Opened '{deck.Name}' as a working copy in the workspace.";
    }

    /// <summary>
    /// Clears the current workspace and detaches it from any imported deck so a new list can be built.
    /// </summary>
    public async Task StartNewDeckAsync(CancellationToken cancellationToken = default)
    {
        refreshCancellationTokenSource?.Cancel();
        ClearLinkedDeckStatus();

        entries.Clear();
        knownCards.Clear();
        SearchResults = Array.Empty<WorkspaceCardView>();
        Analysis = null;
        ClearSuggestions();
        ExportPreview = null;
        ExportStatusMessage = null;
        SearchQuery = string.Empty;
        NewDeckName = string.Empty;
        LinkedDeckName = string.Empty;
        EnsureDefaultWorkspacePiles();
        RefreshDerivedCards();
        State = stateFactory.CreateEmpty("Choose a commander to activate validation and synergy analysis.");
        ResetSuggestionSession(clearFilters: true);

        await importedDeckLibraryState.SetActiveDeckAsync(null, cancellationToken).ConfigureAwait(false);
        ClearPendingDuplicateImport();
        ImportStatusMessage = "Started a brand new deck workspace.";
    }

    public async Task SaveNewDeckAsync(CancellationToken cancellationToken = default)
    {
        ClearLinkedDeckStatus();

        if (IsWorkspaceLinkedToSavedDeck)
        {
            ImportStatusMessage = "This workspace is already linked to a saved deck.";
            return;
        }

        if (Cards.Count == 0)
        {
            ImportStatusMessage = "Add cards to the workspace before saving a new deck.";
            return;
        }

        var requestedName = string.IsNullOrWhiteSpace(NewDeckName)
            ? GetSuggestedWorkspaceDeckName()
            : NewDeckName.Trim();

        var resolvedDeckName = FindImportedDeckByName(requestedName) is null
            ? requestedName
            : ImportedDeckDuplicateResolver.GetNextAvailableCopyName(
                requestedName,
                ImportedDecks.Select(static deck => deck.Name));

        var snapshot = CreatePortableSnapshotFromWorkspace(requireCommander: false, deckName: resolvedDeckName);
        var savedDeck = new ImportedDeckRecord(
            Guid.NewGuid().ToString("N"),
            resolvedDeckName,
            WorkspaceDeckSourceFormatId,
            DateTimeOffset.UtcNow,
            null,
            BuildWorkspaceDocumentText(snapshot),
            snapshot,
            Array.Empty<ImportDiagnostic>(),
            Array.Empty<string>(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["origin"] = "workspace",
            });

        try
        {
            await importedDeckLibraryState.SaveImportedDeckAsync(savedDeck, setActive: true, cancellationToken).ConfigureAwait(false);
            NewDeckName = string.Empty;
            LinkedDeckName = savedDeck.Name;
            ImportStatusMessage = $"Saved '{savedDeck.Name}' to the local library and linked the workspace.";
        }
        catch (JSException exception)
        {
            ImportStatusMessage = $"Saved deck data could not be persisted locally. {exception.Message}";
        }
        catch (InvalidOperationException exception)
        {
            ImportStatusMessage = exception.Message;
        }
    }

    public async Task RenameActiveDeckAsync(CancellationToken cancellationToken = default)
    {
        if (!IsWorkspaceLinkedToSavedDeck)
        {
            SetLinkedDeckStatus("Save the workspace to the local library before renaming it.", hasError: true);
            return;
        }

        var existing = ImportedDecks.FirstOrDefault(deck => string.Equals(deck.ImportedDeckId, ActiveImportedDeckId, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            SetLinkedDeckStatus("Choose a saved deck before renaming it.", hasError: true);
            return;
        }

        var requestedName = LinkedDeckName.Trim();
        if (string.IsNullOrWhiteSpace(requestedName))
        {
            SetLinkedDeckStatus("Enter a deck name before renaming the saved deck.", hasError: true);
            return;
        }

        if (string.Equals(existing.Name, requestedName, StringComparison.OrdinalIgnoreCase))
        {
            LinkedDeckName = existing.Name;
            SetLinkedDeckStatus($"'{existing.Name}' is already the active deck name.", hasError: false);
            return;
        }

        var duplicate = ImportedDecks.FirstOrDefault(deck => !string.Equals(deck.ImportedDeckId, existing.ImportedDeckId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(deck.Name, requestedName, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            SetLinkedDeckStatus($"A saved deck named '{requestedName}' already exists. Choose a different name.", hasError: true);
            return;
        }

        var renamedSnapshot = existing.NormalizedDeck with
        {
            DeckName = requestedName,
        };

        var renamedDeck = existing with
        {
            Name = requestedName,
            NormalizedDeck = renamedSnapshot,
            OriginalDocumentText = string.Equals(existing.SourceFormatId, WorkspaceDeckSourceFormatId, StringComparison.OrdinalIgnoreCase)
                ? BuildWorkspaceDocumentText(renamedSnapshot)
                : existing.OriginalDocumentText,
        };

        try
        {
            await importedDeckLibraryState.UpdateDeckAsync(renamedDeck, cancellationToken).ConfigureAwait(false);
            LinkedDeckName = renamedDeck.Name;
            SetLinkedDeckStatus($"Renamed saved deck to '{renamedDeck.Name}'.", hasError: false);
        }
        catch (JSException exception)
        {
            SetLinkedDeckStatus($"Saved deck data could not be persisted locally. {exception.Message}", hasError: true);
        }
        catch (InvalidOperationException exception)
        {
            SetLinkedDeckStatus(exception.Message, hasError: true);
        }
    }

    public Task UpdateExportFormatAsync(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            SelectedExportFormatId = value;
        }

        return Task.CompletedTask;
    }

    public async Task GenerateExportPreviewAsync(CancellationToken cancellationToken = default)
    {
        ExportPreview = null;
        ExportStatusMessage = null;

        PortableDeckSnapshot snapshot;
        try
        {
            snapshot = CreatePortableSnapshotFromWorkspace(requireCommander: true);
        }
        catch (InvalidOperationException exception)
        {
            ExportStatusMessage = exception.Message;
            return;
        }

        var request = new DeckExportRequestContract
        {
            ImportedDeckId = ActiveImportedDeckId ?? "workspace",
            TargetFormatId = SelectedExportFormatId,
        };

        var preview = await deckWorkspaceClient.ExportAsync(request, snapshot, cancellationToken).ConfigureAwait(false);
        ExportPreview = new ExportPreviewContract
        {
            TargetFormatId = preview.TargetFormatId,
            DocumentText = preview.DocumentText,
            Warnings = preview.Warnings,
            GeneratedUtc = DateTimeOffset.UtcNow,
        };

        ExportStatusMessage = preview.Warnings.Count == 0
            ? $"Prepared {GetFormatDisplayName(preview.TargetFormatId)} export preview."
            : $"Prepared export preview with {preview.Warnings.Count} warning(s).";
    }

    /// <summary>
    /// Updates the current search query text.
    /// </summary>
    public Task UpdateSearchQueryAsync(string searchQuery)
    {
        SearchQuery = searchQuery;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates the active suggestion type filter.
    /// </summary>
    public Task UpdateSuggestionCardTypeFilterAsync(string? cardType)
    {
        SuggestionCardTypeFilter = string.IsNullOrWhiteSpace(cardType) ? string.Empty : cardType.Trim();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates the active suggestion mana-value filter.
    /// </summary>
    public Task UpdateSuggestionManaValueFilterAsync(int? manaValue)
    {
        SuggestionManaValueFilter = manaValue is > -1 ? manaValue : null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates the active suggestion color filter.
    /// </summary>
    public Task UpdateSuggestionColorIdentityFilterAsync(IReadOnlyList<string> colors)
    {
        SuggestionColorIdentityFilter = colors
            .Where(static color => !string.IsNullOrWhiteSpace(color))
            .Select(static color => color.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Updates the active suggestion budget filter.
    /// </summary>
    public Task UpdateSuggestionBudgetEurFilterAsync(decimal? maxEurPrice)
    {
        SuggestionBudgetEurFilter = maxEurPrice is >= 0m ? maxEurPrice : null;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Executes a search against the current server-backed search index.
    /// </summary>
    public async Task SearchAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(SearchQuery))
        {
            SearchResults = Array.Empty<WorkspaceCardView>();
            return;
        }

        try
        {
            IsBusy = true;
            var response = await cardSearchIndexClient.SearchAsync(SearchQuery, GetCommanderCardId(), GetCommanderColors(), cancellationToken).ConfigureAwait(false);
            SearchResults = response.Results.Select(MapSearchResult).ToArray();

            foreach (var card in SearchResults)
            {
                knownCards[card.CardId] = card;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            State = stateFactory.CreateRecovery("Search is temporarily unavailable. Retry after the card index finishes loading.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Loads the default top-synergy recommendations for the active commander.
    /// </summary>
    public Task LoadMagicSuggestionsAsync(CancellationToken cancellationToken = default)
    {
        useTargetedSuggestionFilters = false;
        return RefreshSuggestionsAsync(cancellationToken);
    }

    /// <summary>
    /// Loads filtered recommendations using the current suggestion controls.
    /// </summary>
    public Task LoadTargetedSuggestionsAsync(CancellationToken cancellationToken = default)
    {
        useTargetedSuggestionFilters = true;
        return RefreshSuggestionsAsync(cancellationToken);
    }

    /// <summary>
    /// Loads a new unseen set of recommendations for the current session.
    /// </summary>
    public Task RerollSuggestionsAsync(CancellationToken cancellationToken = default) =>
        RefreshSuggestionsAsync(cancellationToken);

    /// <summary>
    /// Selects the commander and immediately refreshes authoritative validation and analysis.
    /// </summary>
    public async Task SetCommanderAsync(string cardId)
    {
        var previousCommanderCardId = GetCommanderCardId();
        var commanderCard = GetKnownCard(cardId);
        if (!commanderCard.IsCommanderEligible)
        {
            if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
            {
                Analysis = null;
                State = stateFactory.CreateEmpty("Choose a legal commander to activate validation and synergy analysis.");
                ClearSuggestions();
            }

            return;
        }

        foreach (var entry in entries)
        {
            entry.IsCommander = false;
            if (string.Equals(entry.AssignedPileId, CommandZonePileId, StringComparison.OrdinalIgnoreCase))
            {
                entry.AssignedPileId = MainboardPileId;
            }
        }

        var commanderEntry = entries.SingleOrDefault(entry => string.Equals(entry.CardId, cardId, StringComparison.OrdinalIgnoreCase));
        if (commanderEntry is null)
        {
            commanderEntry = new DeckEntryState(cardId)
            {
                Quantity = 1,
            };
            entries.Add(commanderEntry);
        }

        commanderEntry.IsCommander = true;
        commanderEntry.Quantity = 1;
        commanderEntry.AssignedPileId = CommandZonePileId;
        knownCards[cardId] = commanderCard;

        RefreshDerivedCards();
        if (!string.Equals(previousCommanderCardId, cardId, StringComparison.OrdinalIgnoreCase))
        {
            ResetSuggestionSession(clearFilters: false);
        }

        await RefreshInsightsAsync(CancellationToken.None).ConfigureAwait(false);
        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Adds a card to the mainboard and debounces the next validation or analysis refresh.
    /// </summary>
    public async Task AddCardAsync(string cardId)
    {
        var card = GetKnownCard(cardId);
        knownCards[cardId] = card;
        var refreshSuggestionsAfterAdd = hasRequestedSuggestions
            && SuggestedCards.Any(suggestion => string.Equals(suggestion.Card.CardId, cardId, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
        {
            if (card.IsCommanderEligible)
            {
                await SetCommanderAsync(cardId).ConfigureAwait(false);
                return;
            }

            var commanderlessEntry = entries.SingleOrDefault(existing => string.Equals(existing.CardId, cardId, StringComparison.OrdinalIgnoreCase));
            if (commanderlessEntry is null)
            {
                entries.Add(new DeckEntryState(cardId)
                {
                    Quantity = 1,
                    AssignedPileId = MainboardPileId,
                });
            }
            else if (!commanderlessEntry.IsCommander)
            {
                commanderlessEntry.Quantity += 1;
                commanderlessEntry.AssignedPileId ??= MainboardPileId;
            }

            RefreshDerivedCards();
            Analysis = null;
            State = stateFactory.CreateEmpty("Choose a legal commander to activate validation and synergy analysis.");
            ClearSuggestions();
            return;
        }

        var entry = entries.SingleOrDefault(existing => string.Equals(existing.CardId, cardId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            entries.Add(new DeckEntryState(cardId)
            {
                Quantity = 1,
                AssignedPileId = MainboardPileId,
            });
        }
        else if (!entry.IsCommander)
        {
            entry.Quantity += 1;
            entry.AssignedPileId ??= MainboardPileId;
        }

        RefreshDerivedCards();
        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
        await ScheduleRefreshAsync().ConfigureAwait(false);

        if (refreshSuggestionsAfterAdd)
        {
            await RefreshSuggestionsAsync(CancellationToken.None).ConfigureAwait(false);
            return;
        }

        InvalidateSuggestions("Deck changed. Request suggestions again when you want a fresh batch.");
    }

    /// <summary>
    /// Increases the quantity of an existing mainboard card when Commander rules allow duplicates.
    /// </summary>
    public async Task IncrementCardQuantityAsync(string cardId)
    {
        var entry = entries.SingleOrDefault(existing => string.Equals(existing.CardId, cardId, StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.IsCommander)
        {
            return;
        }

        var card = GetKnownCard(cardId);
        if (!card.AllowsMultipleCopies)
        {
            return;
        }

        entry.Quantity += 1;
        entry.AssignedPileId ??= MainboardPileId;
        RefreshDerivedCards();

        if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
        {
            Analysis = null;
            State = stateFactory.CreateEmpty("Choose a legal commander to activate validation and synergy analysis.");
            ClearSuggestions();
            return;
        }

        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
        await ScheduleRefreshAsync().ConfigureAwait(false);
        InvalidateSuggestions("Deck changed. Request suggestions again when you want a fresh batch.");
    }

    /// <summary>
    /// Decreases the quantity of an existing mainboard card without removing the final legal copy.
    /// </summary>
    public async Task DecrementCardQuantityAsync(string cardId)
    {
        var entry = entries.SingleOrDefault(existing => string.Equals(existing.CardId, cardId, StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.IsCommander || entry.Quantity <= 1)
        {
            return;
        }

        var card = GetKnownCard(cardId);
        if (!card.AllowsMultipleCopies)
        {
            return;
        }

        entry.Quantity -= 1;
        RefreshDerivedCards();

        if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
        {
            Analysis = null;
            State = stateFactory.CreateEmpty("Choose a legal commander to activate validation and synergy analysis.");
            ClearSuggestions();
            return;
        }

        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
        await ScheduleRefreshAsync().ConfigureAwait(false);
        InvalidateSuggestions("Deck changed. Request suggestions again when you want a fresh batch.");
    }

    /// <summary>
    /// Moves a card to a new pile while preserving immediate local feedback.
    /// </summary>
    public async Task MoveCardAsync(MoveCardRequest request)
    {
        var entry = entries.SingleOrDefault(existing => string.Equals(existing.CardId, request.CardId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return;
        }

        entry.AssignedPileId = entry.IsCommander ? CommandZonePileId : request.TargetPileId;
        RefreshDerivedCards();
        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
        await ScheduleRefreshAsync().ConfigureAwait(false);
        InvalidateSuggestions("Deck changed. Request suggestions again when you want a fresh batch.");
    }

    /// <summary>
    /// Removes a card from the current deck and refreshes server feedback.
    /// </summary>
    public async Task RemoveCardAsync(string cardId)
    {
        entries.RemoveAll(entry => string.Equals(entry.CardId, cardId, StringComparison.OrdinalIgnoreCase));
        RefreshDerivedCards();

        if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
        {
            Analysis = null;
            State = stateFactory.CreateEmpty("Choose a commander to activate validation and synergy analysis.");
            ClearSuggestions();
            return;
        }
        await PersistActiveImportedDeckAsync().ConfigureAwait(false);
        await ScheduleRefreshAsync().ConfigureAwait(false);
        InvalidateSuggestions("Deck changed. Request suggestions again when you want a fresh batch.");
    }

    private async Task RefreshSuggestionsAsync(CancellationToken cancellationToken)
    {
        var commanderCardId = GetCommanderCardId();
        if (string.IsNullOrWhiteSpace(commanderCardId))
        {
            ClearSuggestions();
            return;
        }

        try
        {
            IsRefreshingSuggestions = true;
            SuggestionsStatusMessage = null;
            hasRequestedSuggestions = true;

            var response = await deckWorkspaceClient.GetSuggestionsAsync(new DeckSuggestionsRequestContract
            {
                Deck = CreateSnapshot(commanderCardId),
                Filters = CreateSuggestionFilters(),
                ExcludedCardIds = seenSuggestedCardIds.ToArray(),
                Limit = 3,
            }, cancellationToken).ConfigureAwait(false);

            SuggestedCards = response.Suggestions
                .Select(MapSuggestion)
                .ToArray();

            foreach (var suggestion in SuggestedCards)
            {
                seenSuggestedCardIds.Add(suggestion.Card.CardId);
                knownCards[suggestion.Card.CardId] = suggestion.Card;
            }

            SuggestionsStatusMessage = SuggestedCards.Count == 0
                ? "No unseen recommendations matched the current filters."
                : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            SuggestedCards = Array.Empty<DeckSuggestionView>();
            SuggestionsStatusMessage = "Recommendations are temporarily unavailable. Try rerolling in a moment.";
        }
        finally
        {
            IsRefreshingSuggestions = false;
        }
    }

    private DeckSuggestionFiltersContract CreateSuggestionFilters() => new()
    {
        CardType = useTargetedSuggestionFilters && !string.IsNullOrWhiteSpace(SuggestionCardTypeFilter) ? SuggestionCardTypeFilter : null,
        ManaValue = useTargetedSuggestionFilters ? SuggestionManaValueFilter : null,
        ColorIdentity = useTargetedSuggestionFilters ? SuggestionColorIdentityFilter : Array.Empty<string>(),
        MaxEurPrice = useTargetedSuggestionFilters ? SuggestionBudgetEurFilter : null,
    };

    private DeckSuggestionView MapSuggestion(DeckSuggestionCardContract suggestion)
    {
        var card = MapSearchResult(suggestion.Card);
        return new DeckSuggestionView(card, suggestion.CombinedScore, suggestion.ThemeScore, suggestion.EdhrecScore);
    }

    private void ResetSuggestionSession(bool clearFilters)
    {
        seenSuggestedCardIds.Clear();
        ClearSuggestions();

        if (!clearFilters)
        {
            useTargetedSuggestionFilters = false;
            return;
        }

        SuggestionCardTypeFilter = string.Empty;
        SuggestionManaValueFilter = null;
        SuggestionBudgetEurFilter = null;
        SuggestionColorIdentityFilter = Array.Empty<string>();
        useTargetedSuggestionFilters = false;
    }

    private void InvalidateSuggestions(string message)
    {
        if (!hasRequestedSuggestions)
        {
            return;
        }

        SuggestedCards = Array.Empty<DeckSuggestionView>();
        SuggestionsStatusMessage = message;
        IsRefreshingSuggestions = false;
        hasRequestedSuggestions = false;
    }

    private void ClearSuggestions()
    {
        SuggestedCards = Array.Empty<DeckSuggestionView>();
        SuggestionsStatusMessage = null;
        IsRefreshingSuggestions = false;
        hasRequestedSuggestions = false;
    }

    private async Task PersistActiveImportedDeckAsync()
    {
        var activeId = importedDeckLibraryState.Library.ActiveDeckId;
        if (string.IsNullOrWhiteSpace(activeId))
        {
            return;
        }

        var existing = importedDeckLibraryState.Library.Decks.FirstOrDefault(deck => string.Equals(deck.ImportedDeckId, activeId, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return;
        }

        try
        {
            var snapshot = CreatePortableSnapshotFromWorkspace(requireCommander: false, deckName: existing.Name);
            var updated = existing with { NormalizedDeck = snapshot };
            await importedDeckLibraryState.UpdateDeckAsync(updated).ConfigureAwait(false);
        }
        catch (JSException exception)
        {
            ImportStatusMessage = $"Saved deck data could not be persisted locally. {exception.Message}";
        }
        catch (Exception)
        {
            // Swallow unexpected persistence errors to avoid breaking the workspace UX.
        }
    }

    /// <summary>
    /// Retries server synchronization after a recoverable failure.
    /// </summary>
    public async Task RetryAsync()
    {
        if (string.IsNullOrWhiteSpace(GetCommanderCardId()))
        {
            State = stateFactory.CreateEmpty("Choose a commander to activate validation and synergy analysis.");
            ClearSuggestions();
            return;
        }

        await RefreshInsightsAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Releases debounced refresh resources when the view model leaves scope.
    /// </summary>
    public void Dispose()
    {
        refreshCancellationTokenSource?.Cancel();
        refreshCancellationTokenSource?.Dispose();
    }

    private ImportedDeckRecord? FindImportedDeckByName(string deckName) =>
        ImportedDecks.FirstOrDefault(deck => string.Equals(deck.Name, deckName, StringComparison.OrdinalIgnoreCase));

    private void SyncLinkedDeckNameForActiveDeck()
    {
        LinkedDeckName = ActiveWorkspaceDeckName ?? string.Empty;
    }

    private void ClearLinkedDeckStatus()
    {
        LinkedDeckStatusMessage = null;
        LinkedDeckStatusHasError = false;
    }

    private void SetLinkedDeckStatus(string message, bool hasError)
    {
        LinkedDeckStatusMessage = message;
        LinkedDeckStatusHasError = hasError;
    }

    private string GetSuggestedWorkspaceDeckName()
    {
        var commanderCardId = GetCommanderCardId();
        if (!string.IsNullOrWhiteSpace(commanderCardId)
            && knownCards.TryGetValue(commanderCardId, out var commanderCard)
            && !string.IsNullOrWhiteSpace(commanderCard.Name))
        {
            return commanderCard.Name;
        }

        return DefaultUnsavedDeckName;
    }

    private void ClearPendingDuplicateImport()
    {
        pendingImportedDeck = null;
    }

    private async Task ScheduleRefreshAsync()
    {
        refreshCancellationTokenSource?.Cancel();
        refreshCancellationTokenSource?.Dispose();
        refreshCancellationTokenSource = new CancellationTokenSource();

        try
        {
            await Task.Delay(180, refreshCancellationTokenSource.Token).ConfigureAwait(false);
            await RefreshInsightsAsync(refreshCancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (refreshCancellationTokenSource.IsCancellationRequested)
        {
        }
    }

    private async Task RefreshInsightsAsync(CancellationToken cancellationToken)
    {
        var commanderCardId = GetCommanderCardId();
        if (string.IsNullOrWhiteSpace(commanderCardId))
        {
            Analysis = null;
            State = stateFactory.CreateEmpty("Choose a commander to activate validation and synergy analysis.");
            return;
        }

        try
        {
            IsBusy = true;
            IsRefreshingInsights = true;
            var snapshot = CreateSnapshot(commanderCardId);
            var validationTask = deckWorkspaceClient.ValidateAsync(snapshot, cancellationToken);
            var analysisTask = deckWorkspaceClient.AnalyzeAsync(snapshot, cancellationToken);

            await Task.WhenAll(validationTask, analysisTask).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            State = stateFactory.CreateReady(await validationTask.ConfigureAwait(false));
            Analysis = await analysisTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            Analysis = null;
            State = stateFactory.CreateRecovery("The workspace lost sync with the server. Retry to refresh validation and analysis.");
        }
        finally
        {
            IsBusy = false;
            IsRefreshingInsights = false;
        }
    }

    private DeckSnapshotContract CreateSnapshot(string commanderCardId) => new()
    {
        DeckId = "workspace-demo",
        Name = "Commander Synergy Sphere",
        CommanderCardId = commanderCardId,
        Entries = entries.Select(static entry => new DeckEntryContract
        {
            CardId = entry.CardId,
            Quantity = entry.Quantity,
            AssignedPileId = entry.AssignedPileId,
            IsCommander = entry.IsCommander,
            IsCompanion = entry.IsCompanion,
        }).ToArray(),
        Piles = Piles,
    };

    private PortableDeckSnapshot CreatePortableSnapshotFromWorkspace(bool requireCommander, string? deckName = null)
    {
        var commanderCardId = GetCommanderCardId();
        if (requireCommander && string.IsNullOrWhiteSpace(commanderCardId))
        {
            throw new InvalidOperationException("Choose a commander before exporting the current workspace.");
        }

        var portableEntries = entries
            .Select(entry =>
            {
                var card = GetKnownCard(entry.CardId);
                return new PortableDeckEntry(
                    entry.CardId,
                    card.Name,
                    card.Name,
                    card.ManaCost,
                    card.TypeLine,
                    card.ColorIdentity,
                    card.SaltScore,
                    card.ImageUri,
                    card.HasMultipleFaces,
                    card.CommanderEligibilityBasis,
                    entry.Quantity,
                    entry.IsCommander ? CommandZonePileId : entry.AssignedPileId ?? MainboardPileId,
                    entry.IsCommander,
                    entry.IsCompanion,
                    ParseConfidence.Exact,
                    card.SourceSetCode,
                    card.SourceCollectorNumber,
                    card.SourceTag);
            })
            .ToArray();

        var sections = Piles
            .Select(pile => new DeckSectionState(
                pile.PileId,
                pile.Name,
                ResolvePileRole(pile.PileId),
                pile.SortOrder,
                portableEntries.Where(entry => string.Equals(entry.SectionId, pile.PileId, StringComparison.OrdinalIgnoreCase)).Sum(static entry => entry.Quantity)))
            .ToArray();

        var resolvedDeckName = string.IsNullOrWhiteSpace(deckName)
            ? ActiveWorkspaceDeckName ?? GetSuggestedWorkspaceDeckName()
            : deckName;

        var commanderCardIds = string.IsNullOrWhiteSpace(commanderCardId)
            ? Array.Empty<string>()
            : [commanderCardId];

        return new PortableDeckSnapshot(
            resolvedDeckName,
            commanderCardIds,
            portableEntries.FirstOrDefault(static entry => entry.IsCompanion)?.CardId,
            portableEntries,
            sections,
            portableEntries.Sum(static entry => entry.Quantity),
            false);
    }

    private static string BuildWorkspaceDocumentText(PortableDeckSnapshot snapshot)
    {
        var lines = new List<string>
        {
            $"Deck: {snapshot.DeckName}",
        };

        foreach (var section in snapshot.Sections.OrderBy(static section => section.SortOrder))
        {
            var sectionEntries = snapshot.Entries
                .Where(entry => string.Equals(entry.SectionId, section.SectionId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(static entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (sectionEntries.Length == 0)
            {
                continue;
            }

            lines.Add(string.Empty);
            lines.Add($"# {section.DisplayName}");

            foreach (var entry in sectionEntries)
            {
                lines.Add($"{entry.Quantity} {entry.DisplayName}");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    private void LoadSnapshotIntoWorkspace(DeckSnapshotContract snapshot, PortableDeckSnapshot portableSnapshot)
    {
        if (snapshot.Piles.Count > 0)
        {
            piles.Clear();
            piles.AddRange(snapshot.Piles.OrderBy(static pile => pile.SortOrder));
            EnsureRequiredWorkspacePiles();
            Piles = piles.ToArray();
        }

        entries.Clear();

        foreach (var entry in snapshot.Entries)
        {
            entries.Add(new DeckEntryState(entry.CardId)
            {
                Quantity = entry.Quantity,
                AssignedPileId = entry.AssignedPileId,
                IsCommander = entry.IsCommander,
                IsCompanion = entry.IsCompanion,
            });
        }

        foreach (var portableEntry in portableSnapshot.Entries.Where(static entry => !string.IsNullOrWhiteSpace(entry.CardId)))
        {
            knownCards[portableEntry.CardId!] = new WorkspaceCardView
            {
                CardId = portableEntry.CardId!,
                Name = portableEntry.DisplayName,
                ManaCost = portableEntry.ManaCost,
                ManaValue = ParseManaValue(portableEntry.ManaCost),
                TypeLine = portableEntry.TypeLine ?? (portableEntry.IsCommander ? "Commander" : "Imported Card"),
                ColorIdentity = portableEntry.ColorIdentity,
                SaltScore = portableEntry.SaltScore,
                ImageUri = portableEntry.ImageUri,
                EurPrice = null,
                HasMultipleFaces = portableEntry.HasMultipleFaces,
                Faces = CreateFacesFromPortableEntry(portableEntry),
                Quantity = portableEntry.Quantity,
                AssignedPileId = portableEntry.SectionId,
                IsCommander = portableEntry.IsCommander,
                IsCompanion = portableEntry.IsCompanion,
                AllowsMultipleCopies = AllowsMultipleCopies(portableEntry.DisplayName, portableEntry.TypeLine, false),
                CommanderEligibilityBasis = portableEntry.CommanderEligibilityBasis,
                SourceSetCode = portableEntry.SourceSetCode,
                SourceCollectorNumber = portableEntry.SourceCollectorNumber,
                SourceTag = portableEntry.SourceTag,
            };
        }

        RefreshDerivedCards();
    }

    private void EnsureRequiredWorkspacePiles()
    {
        EnsurePileExists(CommandZonePileId, "Command Zone", 0);
        EnsurePileExists(MainboardPileId, "Mainboard", 1);

        var reorderedPiles = piles
            .OrderBy(static pile => string.Equals(pile.PileId, CommandZonePileId, StringComparison.OrdinalIgnoreCase) ? 0 : string.Equals(pile.PileId, MainboardPileId, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(static pile => pile.SortOrder)
            .Select(static (pile, index) => new PileDefinitionContract
            {
                PileId = pile.PileId,
                Name = pile.Name,
                SortOrder = index,
            })
            .ToArray();

        piles.Clear();
        piles.AddRange(reorderedPiles);
    }

    private void EnsureDefaultWorkspacePiles()
    {
        piles.Clear();
        piles.AddRange(
        [
            new PileDefinitionContract { PileId = CommandZonePileId, Name = "Command Zone", SortOrder = 0 },
            new PileDefinitionContract { PileId = MainboardPileId, Name = "Mainboard", SortOrder = 1 },            
        ]);

        Piles = piles.OrderBy(static pile => pile.SortOrder).ToArray();
    }

    private void EnsurePileExists(string pileId, string name, int sortOrder)
    {
        if (piles.Any(existing => string.Equals(existing.PileId, pileId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        piles.Add(new PileDefinitionContract
        {
            PileId = pileId,
            Name = name,
            SortOrder = sortOrder,
        });
    }

    private static DeckSectionRole ResolvePileRole(string? pileId)
    {
        return pileId?.Trim().ToLowerInvariant() switch
        {
            CommandZonePileId => DeckSectionRole.Commander,
            "companion" => DeckSectionRole.Companion,
            "sideboard" => DeckSectionRole.Sideboard,
            "maybeboard" => DeckSectionRole.Maybeboard,
            MainboardPileId => DeckSectionRole.Mainboard,
            _ => DeckSectionRole.Custom,
        };
    }

    private string GetFormatDisplayName(string formatId) =>
        supportedExportFormats.Concat(supportedImportFormats)
            .FirstOrDefault(option => string.Equals(option.Value, formatId, StringComparison.OrdinalIgnoreCase))?.Label
        ?? formatId;

    private void RefreshDerivedCards()
    {
        Cards = entries
            .Select(MapEntry)
            .OrderByDescending(static card => card.IsCommander)
            .ThenBy(static card => card.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private WorkspaceCardView MapEntry(DeckEntryState entry)
    {
        var knownCard = GetKnownCard(entry.CardId);
        return knownCard with
        {
            Quantity = entry.Quantity,
            AssignedPileId = entry.IsCommander ? CommandZonePileId : entry.AssignedPileId ?? MainboardPileId,
            IsCommander = entry.IsCommander,
            IsCompanion = entry.IsCompanion,
        };
    }

    private WorkspaceCardView MapSearchResult(CardSearchResultContract result)
    {
        var faces = result.HasMultipleFaces
            ? new[]
            {
                new WorkspaceCardFaceView(result.Name, result.ManaCost, result.TypeLine, result.ImageUri, true),
                new WorkspaceCardFaceView($"{result.Name} Reverse", null, "Alternate face", result.ImageUri, false),
            }
            : new[]
            {
                new WorkspaceCardFaceView(result.Name, result.ManaCost, result.TypeLine, result.ImageUri, true),
            };

        return new WorkspaceCardView
        {
            CardId = result.CardId,
            Name = result.Name,
            ManaCost = result.ManaCost,
            ManaValue = string.IsNullOrWhiteSpace(result.ManaCost) ? result.ManaValue : ParseManaValue(result.ManaCost),
            TypeLine = result.TypeLine,
            ColorIdentity = result.ColorIdentity,
            SaltScore = result.SaltScore,
            ImageUri = result.ImageUri,
            EurPrice = result.EurPrice,
            HasMultipleFaces = result.HasMultipleFaces,
            Faces = faces,
            AssignedPileId = MainboardPileId,
            Quantity = 1,
            AllowsMultipleCopies = AllowsMultipleCopies(result.Name, result.TypeLine, result.AllowsMultipleCopies),
            CommanderEligibilityBasis = result.CommanderEligibilityBasis,
        };
    }

    private static IReadOnlyList<WorkspaceCardFaceView> CreateFacesFromPortableEntry(PortableDeckEntry portableEntry)
    {
        var primaryTypeLine = portableEntry.TypeLine ?? (portableEntry.IsCommander ? "Commander" : "Imported Card");
        if (portableEntry.HasMultipleFaces)
        {
            return
            [
                new WorkspaceCardFaceView(portableEntry.DisplayName, portableEntry.ManaCost, primaryTypeLine, portableEntry.ImageUri, true),
                new WorkspaceCardFaceView($"{portableEntry.DisplayName} Reverse", null, "Alternate face", portableEntry.ImageUri, false),
            ];
        }

        return [new WorkspaceCardFaceView(portableEntry.DisplayName, portableEntry.ManaCost, primaryTypeLine, portableEntry.ImageUri, true)];
    }

    private WorkspaceCardView GetKnownCard(string cardId)
    {
        if (knownCards.TryGetValue(cardId, out var knownCard))
        {
            return knownCard;
        }

        var placeholderCard = new WorkspaceCardView
        {
            CardId = cardId,
            Name = cardId,
            TypeLine = "Unknown Card",
            ColorIdentity = Array.Empty<string>(),
            Faces = [new WorkspaceCardFaceView(cardId, null, "Unknown Card", null, true)],
            AssignedPileId = MainboardPileId,
            Quantity = 1,
            ManaValue = 0m,
            EurPrice = null,
            AllowsMultipleCopies = AllowsMultipleCopies(cardId, "Unknown Card", false),
            CommanderEligibilityBasis = CommanderEligibilityBasis.Unknown,
        };

        knownCards[cardId] = placeholderCard;
        return placeholderCard;
    }

    private string? GetCommanderCardId() => entries.SingleOrDefault(static entry => entry.IsCommander)?.CardId;

    private static bool AllowsMultipleCopies(string name, string? typeLine, bool allowsMultipleCopiesFromMetadata)
    {
        if (allowsMultipleCopiesFromMetadata)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(typeLine)
            && typeLine.Contains("Basic", StringComparison.OrdinalIgnoreCase)
            && typeLine.Contains("Land", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return MultipleCopyCardNames.Contains(name.Trim());
    }

    private static decimal ParseManaValue(string? manaCost)
    {
        if (string.IsNullOrWhiteSpace(manaCost))
        {
            return 0m;
        }

        var total = 0m;
        var symbolStartIndex = 0;
        while (symbolStartIndex < manaCost.Length)
        {
            var openBracketIndex = manaCost.IndexOf('{', symbolStartIndex);
            if (openBracketIndex < 0)
            {
                break;
            }

            var closeBracketIndex = manaCost.IndexOf('}', openBracketIndex + 1);
            if (closeBracketIndex < 0)
            {
                break;
            }

            var symbol = manaCost[(openBracketIndex + 1)..closeBracketIndex];
            if (decimal.TryParse(symbol, NumberStyles.None, CultureInfo.InvariantCulture, out var numericValue))
            {
                total += numericValue;
            }
            else if (symbol is not ("X" or "Y" or "Z"))
            {
                total += 1m;
            }

            symbolStartIndex = closeBracketIndex + 1;
        }

        return total;
    }

    private IReadOnlyList<string> GetCommanderColors()
    {
        var commanderCardId = GetCommanderCardId();
        return commanderCardId is null
            ? Array.Empty<string>()
            : GetKnownCard(commanderCardId).ColorIdentity;
    }

    private sealed class DeckEntryState
    {
        public DeckEntryState(string cardId)
        {
            CardId = cardId;
        }

        public string CardId { get; }

        public int Quantity { get; set; } = 1;

        public string? AssignedPileId { get; set; }

        public bool IsCommander { get; set; }

        public bool IsCompanion { get; set; }
    }
}

public sealed record FormatOptionView(string Value, string Label);

/// <summary>
/// Represents a rendered card in the interactive workspace.
/// </summary>
public sealed record WorkspaceCardView
{
    public required string CardId { get; init; }

    public required string Name { get; init; }

    public string? ManaCost { get; init; }

    public decimal ManaValue { get; init; }

    public required string TypeLine { get; init; }

    public required IReadOnlyList<string> ColorIdentity { get; init; }

    public decimal? SaltScore { get; init; }

    public string? ImageUri { get; init; }

    public decimal? EurPrice { get; init; }

    public bool HasMultipleFaces { get; init; }

    public bool AllowsMultipleCopies { get; init; }

    public CommanderEligibilityBasis CommanderEligibilityBasis { get; init; } = CommanderEligibilityBasis.Unknown;

    public required IReadOnlyList<WorkspaceCardFaceView> Faces { get; init; }

    public string? SourceSetCode { get; init; }

    public string? SourceCollectorNumber { get; init; }

    public string? SourceTag { get; init; }

    public string AssignedPileId { get; init; } = DeckWorkspaceViewModel.MainboardPileId;

    public int Quantity { get; init; } = 1;

    public bool IsCommander { get; init; }

    public bool IsCompanion { get; init; }

    public bool IsCommanderEligible =>
        CommanderEligibilityBasis is CommanderEligibilityBasis.LegendaryCreature or CommanderEligibilityBasis.OracleTextException;
}

/// <summary>
/// Represents a single renderable card face.
/// </summary>
public sealed record WorkspaceCardFaceView(string Name, string? ManaCost, string TypeLine, string? ImageUri, bool IsPrimaryFace);

/// <summary>
/// Represents a rendered recommendation candidate in the interactive workspace.
/// </summary>
public sealed record DeckSuggestionView(WorkspaceCardView Card, decimal CombinedScore, decimal ThemeScore, decimal? EdhrecScore);

/// <summary>
/// Represents a requested pile move for a specific card.
/// </summary>
public sealed record MoveCardRequest(string CardId, string TargetPileId);
