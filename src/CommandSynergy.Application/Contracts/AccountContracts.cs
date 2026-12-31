using System.Text.Json.Serialization;

namespace CommandSynergy.Application.Contracts;

/// <summary>
/// Defines the public outcomes of an email OTP request.
/// </summary>
public static class EmailOtpRequestStatuses
{
    /// <summary>
    /// The request was accepted with a generic pending-verification state.
    /// </summary>
    public const string PendingVerification = "pending-verification";

    /// <summary>
    /// The request limit was reached and the response includes the next allowed request time.
    /// </summary>
    public const string Retry = "retry";
}

/// <summary>
/// Represents a request to begin passwordless email authentication.
/// </summary>
public sealed record RequestEmailOtpRequestContract
{
    [JsonPropertyName("email")]
    public required string Email { get; init; }
}

/// <summary>
/// Represents the generic response to an email authentication request.
/// </summary>
public sealed record RequestEmailOtpResponseContract
{
    [JsonPropertyName("challengeId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ChallengeId { get; init; }

    [JsonPropertyName("expiresAtUtc")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? ExpiresAtUtc { get; init; }

    [JsonPropertyName("retryAfterUtc")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? RetryAfterUtc { get; init; }

    [JsonPropertyName("status")]
    public required string Status { get; init; }
}

/// <summary>
/// Represents a request to verify an email authentication challenge.
/// </summary>
public sealed record VerifyEmailOtpRequestContract
{
    [JsonPropertyName("challengeId")]
    public required Guid ChallengeId { get; init; }

    [JsonPropertyName("email")]
    public required string Email { get; init; }

    [JsonPropertyName("code")]
    public required string Code { get; init; }
}

/// <summary>
/// Represents the public identity associated with an account session.
/// </summary>
public sealed record AccountIdentityContract
{
    [JsonPropertyName("accountId")]
    public required Guid AccountId { get; init; }

    [JsonPropertyName("email")]
    public required string Email { get; init; }

    [JsonPropertyName("createdAtUtc")]
    public required DateTimeOffset CreatedAtUtc { get; init; }
}

/// <summary>
/// Represents an authenticated account session without exposing its cookie credential.
/// </summary>
public sealed record AccountSessionContract
{
    [JsonPropertyName("account")]
    public required AccountIdentityContract Account { get; init; }

    [JsonPropertyName("expiresAtUtc")]
    public required DateTimeOffset ExpiresAtUtc { get; init; }
}

/// <summary>
/// Defines the browser cache actions that preserve unsynchronized deck work during sign-out.
/// </summary>
public sealed record AccountSignOutResponseContract
{
    [JsonPropertyName("clearAccountScopedCache")]
    public required bool ClearAccountScopedCache { get; init; }

    [JsonPropertyName("preserveLocalDeckLibrary")]
    public required bool PreserveLocalDeckLibrary { get; init; }

    [JsonPropertyName("preserveUnsentMutations")]
    public required bool PreserveUnsentMutations { get; init; }
}

/// <summary>
/// Represents a deck record with server-owned revision metadata.
/// </summary>
public sealed record AccountDeckRecordContract
{
    [JsonPropertyName("deck")]
    public required ImportedDeckRecordContract Deck { get; init; }

    [JsonPropertyName("revisionNumber")]
    public required long RevisionNumber { get; init; }

    [JsonPropertyName("createdAtUtc")]
    public required DateTimeOffset CreatedAtUtc { get; init; }

    [JsonPropertyName("updatedAtUtc")]
    public required DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>
/// Represents an account's deck library and its active-deck selection.
/// </summary>
public sealed record AccountDeckLibraryContract
{
    [JsonPropertyName("revisionNumber")]
    public required long RevisionNumber { get; init; }

    [JsonPropertyName("activeImportedDeckId")]
    public string? ActiveImportedDeckId { get; init; }

    [JsonPropertyName("updatedAtUtc")]
    public required DateTimeOffset UpdatedAtUtc { get; init; }

    [JsonPropertyName("decks")]
    public required IReadOnlyList<AccountDeckRecordContract> Decks { get; init; }
}

/// <summary>
/// Represents a deck write guarded by the caller's expected record revision.
/// </summary>
public sealed record SaveAccountDeckRequestContract
{
    [JsonPropertyName("expectedRevisionNumber")]
    public required long ExpectedRevisionNumber { get; init; }

    [JsonPropertyName("deck")]
    public required ImportedDeckRecordContract Deck { get; init; }
}

/// <summary>
/// Represents a deck removal guarded by the caller's expected record revision.
/// </summary>
public sealed record RemoveAccountDeckRequestContract
{
    [JsonPropertyName("importedDeckId")]
    public required string ImportedDeckId { get; init; }

    [JsonPropertyName("expectedRevisionNumber")]
    public required long ExpectedRevisionNumber { get; init; }
}

/// <summary>
/// Represents an active-deck selection guarded by the caller's expected library revision.
/// </summary>
public sealed record SetActiveAccountDeckRequestContract
{
    [JsonPropertyName("activeImportedDeckId")]
    public string? ActiveImportedDeckId { get; init; }

    [JsonPropertyName("expectedLibraryRevisionNumber")]
    public required long ExpectedLibraryRevisionNumber { get; init; }
}
