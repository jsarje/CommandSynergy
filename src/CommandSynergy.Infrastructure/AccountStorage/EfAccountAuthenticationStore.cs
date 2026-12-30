using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace CommandSynergy.Infrastructure.AccountStorage;

internal sealed class EfAccountAuthenticationStore(
    IDbContextFactory<AccountStorageDbContext> contextFactory) : IAccountAuthenticationStore
{
    public async Task<OtpChallengeCreationResult> CreateOtpChallengeAsync(
        Guid challengeId,
        EmailAddress emailAddress,
        byte[] codeHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int maxRequestsPerEmail,
        TimeSpan requestWindow,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({emailAddress.Value}, 0))",
            cancellationToken).ConfigureAwait(false);

        var windowStartUtc = createdAtUtc - requestWindow;
        var recentRequestTimes = await context.OtpChallenges
            .Where(challenge =>
                challenge.NormalizedEmail == emailAddress.Value
                && challenge.CreatedAtUtc > windowStartUtc)
            .OrderBy(challenge => challenge.CreatedAtUtc)
            .Select(challenge => challenge.CreatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (recentRequestTimes.Count >= maxRequestsPerEmail)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new OtpChallengeCreationResult.Throttled(recentRequestTimes[0].Add(requestWindow));
        }

        var pendingChallenge = await context.OtpChallenges
            .SingleOrDefaultAsync(
                challenge =>
                    challenge.NormalizedEmail == emailAddress.Value
                    && challenge.Status == OtpChallengeStatuses.Pending,
                cancellationToken)
            .ConfigureAwait(false);
        if (pendingChallenge is not null)
        {
            pendingChallenge.Status = OtpChallengeStatuses.Superseded;
        }

        context.OtpChallenges.Add(new OtpChallengeEntity
        {
            Id = challengeId,
            NormalizedEmail = emailAddress.Value,
            CodeHash = codeHash,
            Status = OtpChallengeStatuses.Pending,
            CreatedAtUtc = createdAtUtc,
            ExpiresAtUtc = expiresAtUtc,
        });

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new OtpChallengeCreationResult.Created();
    }

    public async Task MarkOtpDeliveryFailedAsync(
        Guid challengeId,
        DateTimeOffset deliveryFailedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var updatedCount = await context.OtpChallenges
            .Where(challenge => challenge.Id == challengeId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(
                        challenge => challenge.Status,
                        challenge => challenge.Status == OtpChallengeStatuses.Pending
                            ? OtpChallengeStatuses.DeliveryFailed
                            : challenge.Status)
                    .SetProperty(
                        challenge => challenge.DeliveryFailedAtUtc,
                        (DateTimeOffset?)deliveryFailedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);

        if (updatedCount != 1)
        {
            throw new InvalidOperationException("The OTP challenge was not found when recording delivery failure.");
        }
    }

    public async Task<OtpChallengeVerificationResult> VerifyOtpAndCreateSessionAsync(
        Guid challengeId,
        EmailAddress emailAddress,
        byte[] candidateCodeHash,
        Guid sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset sessionExpiresAtUtc,
        int maxAttempts,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var challenge = await context.OtpChallenges
            .FromSqlInterpolated(
                $"SELECT * FROM otp_challenges WHERE \"Id\" = {challengeId} AND \"NormalizedEmail\" = {emailAddress.Value} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (challenge is null
            || challenge.Status != OtpChallengeStatuses.Pending
            || challenge.ExpiresAtUtc <= nowUtc)
        {
            return new OtpChallengeVerificationResult.Rejected();
        }

        if (challenge.AttemptCount >= maxAttempts)
        {
            challenge.Status = OtpChallengeStatuses.Exhausted;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new OtpChallengeVerificationResult.Rejected();
        }

        if (!EmailOtpCodeHasher.VerifyHash(candidateCodeHash, challenge.CodeHash))
        {
            challenge.AttemptCount++;
            if (challenge.AttemptCount >= maxAttempts)
            {
                challenge.Status = OtpChallengeStatuses.Exhausted;
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new OtpChallengeVerificationResult.Rejected();
        }

        var account = await context.Accounts
            .SingleOrDefaultAsync(
                candidate => candidate.NormalizedEmail == emailAddress.Value,
                cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            account = new AccountEntity
            {
                Id = Guid.NewGuid(),
                NormalizedEmail = emailAddress.Value,
                CreatedAtUtc = nowUtc,
            };
            context.Accounts.Add(account);
        }

        challenge.Status = OtpChallengeStatuses.Consumed;
        context.AccountSessions.Add(new AccountSessionEntity
        {
            Id = sessionId,
            AccountId = account.Id,
            SourceChallengeId = challenge.Id,
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = sessionExpiresAtUtc,
        });

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new OtpChallengeVerificationResult.Authenticated(
            sessionId,
            new AccountSessionContract
            {
                Account = new AccountIdentityContract
                {
                    AccountId = account.Id,
                    Email = account.NormalizedEmail,
                    CreatedAtUtc = account.CreatedAtUtc,
                },
                ExpiresAtUtc = sessionExpiresAtUtc,
            });
    }

    public async Task<AccountSessionContract?> GetAccountSessionAsync(
        Guid sessionId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var session = await (
                from accountSession in context.AccountSessions
                join account in context.Accounts on accountSession.AccountId equals account.Id
                where accountSession.Id == sessionId
                    && accountSession.RevokedAtUtc == null
                    && accountSession.ExpiresAtUtc > nowUtc
                select new
                {
                    AccountId = account.Id,
                    account.NormalizedEmail,
                    account.CreatedAtUtc,
                    accountSession.ExpiresAtUtc,
                })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            return null;
        }

        return new AccountSessionContract
        {
            Account = new AccountIdentityContract
            {
                AccountId = session.AccountId,
                Email = session.NormalizedEmail,
                CreatedAtUtc = session.CreatedAtUtc,
            },
            ExpiresAtUtc = session.ExpiresAtUtc,
        };
    }

    public async Task<bool> RevokeAccountSessionAsync(
        Guid sessionId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var updatedCount = await context.AccountSessions
            .Where(session => session.Id == sessionId && session.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    session => session.RevokedAtUtc,
                    (DateTimeOffset?)revokedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);

        return updatedCount == 1;
    }
}

internal static class OtpChallengeStatuses
{
    public const string Pending = "Pending";
    public const string Consumed = "Consumed";
    public const string DeliveryFailed = "DeliveryFailed";
    public const string Superseded = "Superseded";
    public const string Exhausted = "Exhausted";
}
