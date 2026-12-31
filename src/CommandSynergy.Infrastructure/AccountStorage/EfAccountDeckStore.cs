using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CommandSynergy.Infrastructure.AccountStorage;

internal sealed class EfAccountDeckStore(
    IDbContextFactory<AccountStorageDbContext> contextFactory) : IAccountDeckStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<AccountDeckLibraryContract> LoadLibraryAsync(
        Guid accountId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await LoadLibraryAsync(context, accountId, nowUtc, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        Guid accountId,
        AccountDeckMutationBatchRequestContract batch,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var accountIdText = accountId.ToString("D");
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({accountIdText}, 0))",
            cancellationToken).ConfigureAwait(false);

        var requestHash = ComputeRequestHash(batch);
        var previousReceipt = await context.AccountDeckMutationReceipts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                receipt => receipt.AccountId == accountId && receipt.MutationId == batch.MutationId,
                cancellationToken)
            .ConfigureAwait(false);
        if (previousReceipt is not null)
        {
            if (!CryptographicOperations.FixedTimeEquals(requestHash, previousReceipt.RequestHash))
            {
                throw new AccountDeckMutationIdReuseException();
            }

            var previousResponse = JsonSerializer.Deserialize<AccountDeckMutationBatchResponseContract>(
                previousReceipt.ResponseJson,
                SerializerOptions)
                ?? throw new JsonException("The saved account deck mutation response was empty.");
            var latestLibrary = await LoadLibraryAsync(context, accountId, nowUtc, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return previousResponse with { Library = latestLibrary };
        }

        var library = await context.AccountLibraries
            .SingleOrDefaultAsync(candidate => candidate.AccountId == accountId, cancellationToken)
            .ConfigureAwait(false);
        var initialLibraryRevision = library?.RevisionNumber ?? 0L;
        var results = new AccountDeckMutationResultContract?[batch.Mutations.Count];

        for (var index = 0; index < batch.Mutations.Count; index++)
        {
            switch (batch.Mutations[index])
            {
                case SaveAccountDeckMutationContract save:
                    var saveResult = await ApplySaveAsync(
                        context,
                        accountId,
                        save.Request,
                        index,
                        nowUtc,
                        cancellationToken).ConfigureAwait(false);
                    results[index] = saveResult;
                    if (saveResult.Status == AccountDeckMutationStatuses.Applied)
                    {
                        AdvanceLibrary(context, accountId, nowUtc, ref library);
                    }
                    break;
                case RemoveAccountDeckMutationContract remove:
                    var removeResult = await ApplyRemoveAsync(
                        context,
                        accountId,
                        remove.Request,
                        index,
                        library,
                        cancellationToken).ConfigureAwait(false);
                    results[index] = removeResult;
                    if (removeResult.Status == AccountDeckMutationStatuses.Applied)
                    {
                        AdvanceLibrary(context, accountId, nowUtc, ref library);
                    }
                    break;
                case SetActiveAccountDeckMutationContract:
                    break;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        for (var index = 0; index < batch.Mutations.Count; index++)
        {
            if (batch.Mutations[index] is not SetActiveAccountDeckMutationContract active)
            {
                continue;
            }

            var request = active.Request;
            if (request.ExpectedLibraryRevisionNumber != initialLibraryRevision)
            {
                results[index] = CreateResult(index, AccountDeckMutationStatuses.Conflict);
                continue;
            }

            AccountDeckEntity? selectedDeck = null;
            if (request.ActiveImportedDeckId is { } activeDeckId)
            {
                selectedDeck = await FindDeckAsync(context, accountId, activeDeckId, cancellationToken).ConfigureAwait(false);
                if (selectedDeck is null)
                {
                    results[index] = CreateResult(index, AccountDeckMutationStatuses.NotFound);
                    continue;
                }
            }

            if (string.Equals(
                    library?.ActiveImportedDeckId,
                    selectedDeck?.ImportedDeckId,
                    StringComparison.OrdinalIgnoreCase))
            {
                results[index] = CreateResult(index, AccountDeckMutationStatuses.Unchanged);
                continue;
            }

            if (library is null)
            {
                library = new AccountLibraryEntity
                {
                    AccountId = accountId,
                    UpdatedAtUtc = nowUtc,
                };
                context.AccountLibraries.Add(library);
            }

            library.ActiveImportedDeckId = selectedDeck?.ImportedDeckId;
            library.RevisionNumber++;
            library.UpdatedAtUtc = nowUtc;
            results[index] = CreateResult(index, AccountDeckMutationStatuses.Applied);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var response = new AccountDeckMutationBatchResponseContract
        {
            Library = await LoadLibraryAsync(context, accountId, nowUtc, cancellationToken).ConfigureAwait(false),
            Results = results
                .Select((result, index) => result
                    ?? throw new InvalidOperationException($"Mutation result {index} was not produced."))
                .ToArray(),
        };
        context.AccountDeckMutationReceipts.Add(new AccountDeckMutationReceiptEntity
        {
            AccountId = accountId,
            MutationId = batch.MutationId,
            RequestHash = requestHash,
            ResponseJson = JsonSerializer.Serialize(response, SerializerOptions),
            CreatedAtUtc = nowUtc,
        });

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return response;
    }

    private static async Task<AccountDeckMutationResultContract> ApplySaveAsync(
        AccountStorageDbContext context,
        Guid accountId,
        SaveAccountDeckRequestContract request,
        int index,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var requestedDeck = request.Deck;
        var existingDeck = await FindDeckAsync(
            context,
            accountId,
            requestedDeck.ImportedDeckId,
            cancellationToken).ConfigureAwait(false);

        if (existingDeck is null)
        {
            if (request.ExpectedRevisionNumber != 0)
            {
                return CreateResult(index, AccountDeckMutationStatuses.NotFound);
            }

            var payloadJson = JsonSerializer.Serialize(requestedDeck, SerializerOptions);
            var newDeck = new AccountDeckEntity
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                ImportedDeckId = requestedDeck.ImportedDeckId,
                Name = requestedDeck.Name,
                PayloadJson = payloadJson,
                RevisionNumber = 1,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            };
            context.AccountDecks.Add(newDeck);
            context.AccountDeckRevisions.Add(CreateRevision(newDeck, payloadJson, nowUtc));
            return CreateResult(
                index,
                AccountDeckMutationStatuses.Applied,
                CreateRecord(requestedDeck, newDeck.RevisionNumber, nowUtc, nowUtc));
        }

        var currentRecord = CreateRecord(
            DeserializeDeck(existingDeck.PayloadJson),
            existingDeck.RevisionNumber,
            existingDeck.CreatedAtUtc,
            existingDeck.UpdatedAtUtc);
        if (request.ExpectedRevisionNumber != existingDeck.RevisionNumber)
        {
            return CreateResult(index, AccountDeckMutationStatuses.Conflict, currentRecord);
        }

        var canonicalDeck = requestedDeck with { ImportedDeckId = existingDeck.ImportedDeckId };
        var updatedPayloadJson = JsonSerializer.Serialize(canonicalDeck, SerializerOptions);
        existingDeck.Name = canonicalDeck.Name;
        existingDeck.PayloadJson = updatedPayloadJson;
        existingDeck.RevisionNumber++;
        existingDeck.UpdatedAtUtc = nowUtc;
        context.AccountDeckRevisions.Add(CreateRevision(existingDeck, updatedPayloadJson, nowUtc));
        return CreateResult(
            index,
            AccountDeckMutationStatuses.Applied,
            CreateRecord(canonicalDeck, existingDeck.RevisionNumber, existingDeck.CreatedAtUtc, nowUtc));
    }

    private static async Task<AccountDeckMutationResultContract> ApplyRemoveAsync(
        AccountStorageDbContext context,
        Guid accountId,
        RemoveAccountDeckRequestContract request,
        int index,
        AccountLibraryEntity? library,
        CancellationToken cancellationToken)
    {
        var existingDeck = await FindDeckAsync(context, accountId, request.ImportedDeckId, cancellationToken).ConfigureAwait(false);
        if (existingDeck is null)
        {
            return CreateResult(index, AccountDeckMutationStatuses.NotFound);
        }

        var currentRecord = CreateRecord(
            DeserializeDeck(existingDeck.PayloadJson),
            existingDeck.RevisionNumber,
            existingDeck.CreatedAtUtc,
            existingDeck.UpdatedAtUtc);
        if (request.ExpectedRevisionNumber != existingDeck.RevisionNumber)
        {
            return CreateResult(index, AccountDeckMutationStatuses.Conflict, currentRecord);
        }

        if (library is not null
            && string.Equals(library.ActiveImportedDeckId, existingDeck.ImportedDeckId, StringComparison.OrdinalIgnoreCase))
        {
            library.ActiveImportedDeckId = null;
        }

        context.AccountDecks.Remove(existingDeck);
        return CreateResult(index, AccountDeckMutationStatuses.Applied);
    }

    private static void AdvanceLibrary(
        AccountStorageDbContext context,
        Guid accountId,
        DateTimeOffset nowUtc,
        ref AccountLibraryEntity? library)
    {
        if (library is null)
        {
            library = new AccountLibraryEntity
            {
                AccountId = accountId,
                UpdatedAtUtc = nowUtc,
            };
            context.AccountLibraries.Add(library);
        }

        library.RevisionNumber++;
        library.UpdatedAtUtc = nowUtc;
    }

    private static async Task<AccountDeckEntity?> FindDeckAsync(
        AccountStorageDbContext context,
        Guid accountId,
        string importedDeckId,
        CancellationToken cancellationToken) =>
        await context.AccountDecks.SingleOrDefaultAsync(
            deck => deck.AccountId == accountId
                && deck.ImportedDeckId.ToLower() == importedDeckId.ToLowerInvariant(),
            cancellationToken).ConfigureAwait(false);

    private static async Task<AccountDeckLibraryContract> LoadLibraryAsync(
        AccountStorageDbContext context,
        Guid accountId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var library = await context.AccountLibraries
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.AccountId == accountId, cancellationToken)
            .ConfigureAwait(false);
        var decks = await context.AccountDecks
            .AsNoTracking()
            .Where(deck => deck.AccountId == accountId)
            .OrderByDescending(deck => deck.UpdatedAtUtc)
            .ThenBy(deck => deck.ImportedDeckId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new AccountDeckLibraryContract
        {
            RevisionNumber = library?.RevisionNumber ?? 0,
            ActiveImportedDeckId = library?.ActiveImportedDeckId,
            UpdatedAtUtc = library?.UpdatedAtUtc ?? nowUtc,
            Decks = decks.Select(deck => new AccountDeckRecordContract
            {
                Deck = DeserializeDeck(deck.PayloadJson),
                RevisionNumber = deck.RevisionNumber,
                CreatedAtUtc = deck.CreatedAtUtc,
                UpdatedAtUtc = deck.UpdatedAtUtc,
            }).ToArray(),
        };
    }

    private static AccountDeckRevisionEntity CreateRevision(
        AccountDeckEntity deck,
        string payloadJson,
        DateTimeOffset createdAtUtc) =>
        new()
        {
            AccountDeckId = deck.Id,
            RevisionNumber = deck.RevisionNumber,
            PayloadJson = payloadJson,
            CreatedAtUtc = createdAtUtc,
        };

    private static AccountDeckRecordContract CreateRecord(
        ImportedDeckRecordContract deck,
        long revisionNumber,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc) =>
        new()
        {
            Deck = deck,
            RevisionNumber = revisionNumber,
            CreatedAtUtc = createdAtUtc,
            UpdatedAtUtc = updatedAtUtc,
        };

    private static AccountDeckMutationResultContract CreateResult(
        int index,
        string status,
        AccountDeckRecordContract? currentDeck = null) =>
        new()
        {
            MutationIndex = index,
            Status = status,
            CurrentDeck = currentDeck,
        };

    private static ImportedDeckRecordContract DeserializeDeck(string payloadJson) =>
        JsonSerializer.Deserialize<ImportedDeckRecordContract>(payloadJson, SerializerOptions)
        ?? throw new JsonException("The saved account deck payload was empty.");

    private static byte[] ComputeRequestHash(AccountDeckMutationBatchRequestContract batch)
    {
        var json = JsonSerializer.Serialize(batch, SerializerOptions);
        return SHA256.HashData(Encoding.UTF8.GetBytes(json));
    }
}
