using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Validates account deck operations and coordinates their persistence.
/// </summary>
public sealed class AccountDeckService(IAccountDeckStore accountDeckStore, TimeProvider timeProvider)
{
    /// <summary>
    /// Loads the library owned by the authenticated account.
    /// </summary>
    public Task<AccountDeckLibraryContract> LoadAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("An account ID is required.", nameof(accountId));
        }

        return accountDeckStore.LoadLibraryAsync(accountId, timeProvider.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Validates and applies an idempotent batch of account deck mutations.
    /// </summary>
    public Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        Guid accountId,
        AccountDeckMutationBatchRequestContract batch,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("An account ID is required.", nameof(accountId));
        }

        ArgumentNullException.ThrowIfNull(batch);
        ValidateBatch(batch);
        return accountDeckStore.ApplyMutationsAsync(accountId, batch, timeProvider.GetUtcNow(), cancellationToken);
    }

    private static void ValidateBatch(AccountDeckMutationBatchRequestContract batch)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (batch.MutationId == Guid.Empty)
        {
            errors[nameof(batch.MutationId)] = ["A mutation ID is required."];
        }

        if (batch.Mutations is null || batch.Mutations.Count == 0)
        {
            errors[nameof(batch.Mutations)] = ["At least one mutation is required."];
        }
        else
        {
            var deckIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activeSelectionCount = 0;

            for (var index = 0; index < batch.Mutations.Count; index++)
            {
                var mutation = batch.Mutations[index];
                var propertyName = $"{nameof(batch.Mutations)}[{index}]";
                switch (mutation)
                {
                    case SaveAccountDeckMutationContract save:
                        ValidateSave(save.Request, propertyName, deckIds, errors);
                        break;
                    case RemoveAccountDeckMutationContract remove:
                        ValidateRemove(remove.Request, propertyName, deckIds, errors);
                        break;
                    case SetActiveAccountDeckMutationContract active:
                        activeSelectionCount++;
                        ValidateActiveSelection(active.Request, propertyName, errors);
                        break;
                    default:
                        errors[propertyName] = ["The mutation type is not supported."];
                        break;
                }
            }

            if (activeSelectionCount > 1)
            {
                errors[nameof(batch.Mutations)] = ["A batch can contain only one active-deck selection."];
            }
        }

        if (errors.Count > 0)
        {
            throw new AccountDeckMutationValidationException(errors);
        }
    }

    private static void ValidateSave(
        SaveAccountDeckRequestContract? request,
        string propertyName,
        HashSet<string> deckIds,
        IDictionary<string, string[]> errors)
    {
        if (request is null)
        {
            errors[propertyName] = ["A save request is required."];
            return;
        }

        var deck = request.Deck;
        if (deck is null
            || string.IsNullOrWhiteSpace(deck.ImportedDeckId)
            || deck.ImportedDeckId.Length > 128
            || string.IsNullOrWhiteSpace(deck.Name)
            || deck.Name.Length > 256
            || deck.NormalizedDeck is null
            || !string.Equals(deck.Name, deck.NormalizedDeck.DeckName, StringComparison.Ordinal))
        {
            errors[propertyName] = ["The deck ID, name, and normalized deck name must be valid and consistent."];
            return;
        }

        if (request.ExpectedRevisionNumber < 0)
        {
            errors[propertyName] = ["The expected deck revision cannot be negative."];
            return;
        }

        if (!deckIds.Add(deck.ImportedDeckId))
        {
            errors[propertyName] = ["A deck can be mutated only once in a batch."];
        }
    }

    private static void ValidateRemove(
        RemoveAccountDeckRequestContract? request,
        string propertyName,
        HashSet<string> deckIds,
        IDictionary<string, string[]> errors)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.ImportedDeckId)
            || request.ImportedDeckId.Length > 128
            || request.ExpectedRevisionNumber < 1)
        {
            errors[propertyName] = ["A valid deck ID and positive expected revision are required."];
            return;
        }

        if (!deckIds.Add(request.ImportedDeckId))
        {
            errors[propertyName] = ["A deck can be mutated only once in a batch."];
        }
    }

    private static void ValidateActiveSelection(
        SetActiveAccountDeckRequestContract? request,
        string propertyName,
        IDictionary<string, string[]> errors)
    {
        if (request is null
            || request.ExpectedLibraryRevisionNumber < 0
            || request.ActiveImportedDeckId is { } deckId
                && (string.IsNullOrWhiteSpace(deckId) || deckId.Length > 128))
        {
            errors[propertyName] = ["A valid library revision and optional deck ID are required."];
        }
    }
}

/// <summary>
/// Indicates that an account deck mutation batch does not satisfy its contract.
/// </summary>
public sealed class AccountDeckMutationValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("The account deck mutation batch is invalid.")
{
    /// <summary>
    /// Gets the validation errors keyed by request field.
    /// </summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// Indicates that a mutation ID was reused for a different request payload.
/// </summary>
public sealed class AccountDeckMutationIdReuseException()
    : InvalidOperationException("The mutation ID has already been used for a different request.");
