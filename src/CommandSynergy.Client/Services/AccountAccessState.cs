using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Describes one explicit account-access screen state.
/// </summary>
public abstract record AccountAccessState
{
    /// <summary>
    /// The browser is checking for an existing account session.
    /// </summary>
    public sealed record CheckingSession : AccountAccessState;

    /// <summary>
    /// The player can enter an email address to request a sign-in code.
    /// </summary>
    public sealed record EmailEntry(string Email, AccountAccessNotice? Notice = null) : AccountAccessState;

    /// <summary>
    /// A sign-in code request is in progress.
    /// </summary>
    public sealed record RequestingCode(string Email) : AccountAccessState;

    /// <summary>
    /// The player can enter a code for the current challenge.
    /// </summary>
    public sealed record CodeEntry(
        string Email,
        Guid ChallengeId,
        DateTimeOffset? ExpiresAtUtc,
        AccountAccessNotice? Notice = null) : AccountAccessState;

    /// <summary>
    /// A submitted sign-in code is being verified.
    /// </summary>
    public sealed record VerifyingCode(
        string Email,
        Guid ChallengeId,
        DateTimeOffset? ExpiresAtUtc) : AccountAccessState;

    /// <summary>
    /// The browser has an authenticated account session.
    /// </summary>
    public sealed record SignedIn(
        AccountSessionContract Session,
        AccountAccessNotice? Notice = null) : AccountAccessState;

    /// <summary>
    /// The account session is being revoked.
    /// </summary>
    public sealed record SigningOut(AccountSessionContract Session) : AccountAccessState;
}

/// <summary>
/// Identifies the kind of status message presented by the account-access panel.
/// </summary>
public enum AccountAccessNoticeKind
{
    Information,
    Error,
}

/// <summary>
/// Represents accessible feedback for an account-access action.
/// </summary>
public sealed record AccountAccessNotice(string Message, AccountAccessNoticeKind Kind);
