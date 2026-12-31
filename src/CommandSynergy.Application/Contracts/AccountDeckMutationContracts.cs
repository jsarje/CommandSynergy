using System.Text.Json.Serialization;

namespace CommandSynergy.Application.Contracts;

/// <summary>
/// Defines the outcomes of a revision-guarded account deck mutation.
/// </summary>
public static class AccountDeckMutationStatuses
{
    /// <summary>
    /// The requested mutation was applied.
    /// </summary>
    public const string Applied = "applied";

    /// <summary>
    /// The requested revision did not match the current account data.
    /// </summary>
    public const string Conflict = "conflict";

    /// <summary>
    /// The requested deck does not exist in the account library.
    /// </summary>
    public const string NotFound = "not-found";

    /// <summary>
    /// The requested state was already current.
    /// </summary>
    public const string Unchanged = "unchanged";
}

/// <summary>
/// Represents one typed mutation in an account deck library batch.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SaveAccountDeckMutationContract), "save")]
[JsonDerivedType(typeof(RemoveAccountDeckMutationContract), "remove")]
[JsonDerivedType(typeof(SetActiveAccountDeckMutationContract), "set-active")]
public abstract record AccountDeckMutationContract;

/// <summary>
/// Saves or updates one account deck.
/// </summary>
public sealed record SaveAccountDeckMutationContract : AccountDeckMutationContract
{
    /// <summary>
    /// Gets the deck write guarded by its expected record revision.
    /// </summary>
    [JsonPropertyName("request")]
    public required SaveAccountDeckRequestContract Request { get; init; }
}

/// <summary>
/// Removes one account deck.
/// </summary>
public sealed record RemoveAccountDeckMutationContract : AccountDeckMutationContract
{
    /// <summary>
    /// Gets the deck removal guarded by its expected record revision.
    /// </summary>
    [JsonPropertyName("request")]
    public required RemoveAccountDeckRequestContract Request { get; init; }
}

/// <summary>
/// Changes the active deck in an account library.
/// </summary>
public sealed record SetActiveAccountDeckMutationContract : AccountDeckMutationContract
{
    /// <summary>
    /// Gets the active-deck selection guarded by its expected library revision.
    /// </summary>
    [JsonPropertyName("request")]
    public required SetActiveAccountDeckRequestContract Request { get; init; }
}

/// <summary>
/// Represents an idempotent batch of account deck mutations.
/// </summary>
public sealed record AccountDeckMutationBatchRequestContract
{
    /// <summary>
    /// Gets the stable key used to replay a mutation batch safely.
    /// </summary>
    [JsonPropertyName("mutationId")]
    public required Guid MutationId { get; init; }

    /// <summary>
    /// Gets the ordered deck mutations in this batch.
    /// </summary>
    [JsonPropertyName("mutations")]
    public required IReadOnlyList<AccountDeckMutationContract> Mutations { get; init; }
}

/// <summary>
/// Represents one result in an account deck mutation batch.
/// </summary>
public sealed record AccountDeckMutationResultContract
{
    /// <summary>
    /// Gets the zero-based index of the mutation in the submitted batch.
    /// </summary>
    [JsonPropertyName("mutationIndex")]
    public required int MutationIndex { get; init; }

    /// <summary>
    /// Gets the result status for the mutation.
    /// </summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>
    /// Gets the current deck when the mutation conflicts with a stored deck.
    /// </summary>
    [JsonPropertyName("currentDeck")]
    public AccountDeckRecordContract? CurrentDeck { get; init; }
}

/// <summary>
/// Represents the latest library and per-mutation results after a batch is processed.
/// </summary>
public sealed record AccountDeckMutationBatchResponseContract
{
    /// <summary>
    /// Gets the latest account deck library.
    /// </summary>
    [JsonPropertyName("library")]
    public required AccountDeckLibraryContract Library { get; init; }

    /// <summary>
    /// Gets the result for each submitted mutation, in request order.
    /// </summary>
    [JsonPropertyName("results")]
    public required IReadOnlyList<AccountDeckMutationResultContract> Results { get; init; }
}
