using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace CommandSynergy.Infrastructure.AccountStorage;

internal sealed class EfAccountAuthenticationStore(
    IDbContextFactory<AccountStorageDbContext> contextFactory) : IAccountAuthenticationStore
{
    private const string PendingStatus = "Pending";
    private const string SupersededStatus = "Superseded";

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
                    && challenge.Status == PendingStatus,
                cancellationToken)
            .ConfigureAwait(false);
        if (pendingChallenge is not null)
        {
            pendingChallenge.Status = SupersededStatus;
        }

        context.OtpChallenges.Add(new OtpChallengeEntity
        {
            Id = challengeId,
            NormalizedEmail = emailAddress.Value,
            CodeHash = codeHash,
            Status = PendingStatus,
            CreatedAtUtc = createdAtUtc,
            ExpiresAtUtc = expiresAtUtc,
        });

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new OtpChallengeCreationResult.Created();
    }
}
