using CommandSynergy.Application.Analysis;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Cards;
using CommandSynergy.Infrastructure.CardMetadata;
using CommandSynergy.Infrastructure.Scryfall;
using CommandSynergy.Infrastructure.Tests;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Tests.CardMetadata;

public sealed class CardMetadataQueryServiceLocalSearchTests
{
    [Fact]
    public async Task SearchAsync_prefers_exact_name_matches_and_applies_color_filters()
    {
        var store = new StubMetadataStore(CreateSnapshot(
            new CardMetadataRecord("sol-ring", "oracle-1", "Sol Ring", "Artifact", Array.Empty<string>(), "{1}", 1m, null, null, false),
            new CardMetadataRecord("sol-ring-white", "oracle-2", "Sol Ring", "Artifact", ["W"], "{1}{W}", 2m, null, null, false),
            new CardMetadataRecord("solar-blast", "oracle-3", "Solar Blast", "Instant", ["R"], "{3}{R}", 4m, null, null, false)));
        var builder = new CountingSearchIndexSnapshotBuilder();
        var sut = CreateSut(store, builder);

        var results = await sut.SearchAsync(new CardSearchQueryContract
        {
            Query = "Sol Ring",
            Colors = ["W"],
        });

        results.Should().ContainSingle();
        results[0].CardId.Should().Be("sol-ring-white");
        builder.BuildCount.Should().Be(1);
    }

    [Fact]
    public async Task SearchAsync_and_GetSnapshotVersion_reuse_cached_search_index_until_snapshot_changes()
    {
        var snapshotV1 = CreateSnapshot(
            new CardMetadataRecord("sol-ring", "oracle-1", "Sol Ring", "Artifact", Array.Empty<string>(), "{1}", 1m, null, null, false));
        var snapshotV2 = new CardMetadataSnapshot(
            "snapshot-v2",
            snapshotV1.SourcePath,
            snapshotV1.LastUpdatedUtc.AddMinutes(5),
            [
                .. snapshotV1.Cards,
                new CardMetadataRecord("arcane-signet", "oracle-2", "Arcane Signet", "Artifact", Array.Empty<string>(), "{2}", 2m, null, null, false),
            ]);
        var store = new StubMetadataStore(snapshotV1);
        var builder = new CountingSearchIndexSnapshotBuilder();
        var sut = CreateSut(store, builder);

        (await sut.GetSnapshotVersionAsync()).Should().Be("search-v1");
        (await sut.SearchAsync(new CardSearchQueryContract { Query = "Sol" })).Should().ContainSingle();
        builder.BuildCount.Should().Be(1);

        store.Snapshot = snapshotV2;

        (await sut.GetSnapshotVersionAsync()).Should().Be("search-v1");
        (await sut.SearchAsync(new CardSearchQueryContract { Query = "Arcane" })).Should().ContainSingle();
        builder.BuildCount.Should().Be(2);
    }

    [Fact]
    public async Task SearchAsync_reuses_mass_land_denial_ids_for_repeated_fallback_searches()
    {
        var store = new StubMetadataStore(CreateSnapshot());
        var builder = new CountingSearchIndexSnapshotBuilder();
        var cache = new TestDistributedCache();
        var scryfallClient = new UnexpectedScryfallClient(allowFallback: true)
        {
            MassLandDenialIds = new HashSet<string>(["tagged-card-id"], StringComparer.OrdinalIgnoreCase),
        };
        var sut = CreateSut(
            store,
            builder,
            scryfallClient,
            new ScryfallCardMapper(new ThemeMatchingService()),
            cache);

        var firstResults = await sut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });
        var secondResults = await sut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });

        firstResults.Should().ContainSingle(result => result.IsMassLandDenial);
        secondResults.Should().ContainSingle(result => result.IsMassLandDenial);
        scryfallClient.OracleTagFetchCount.Should().Be(1);
    }

    [Fact]
    public async Task Concurrent_fallback_searches_share_one_mass_land_denial_fetch()
    {
        var store = new StubMetadataStore(CreateSnapshot());
        var builder = new CountingSearchIndexSnapshotBuilder();
        var cache = new TestDistributedCache();
        var massLandDenialIds = new HashSet<string>(["tagged-card-id"], StringComparer.OrdinalIgnoreCase);
        var fetchResult = new TaskCompletionSource<IReadOnlySet<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scryfallClient = new UnexpectedScryfallClient(allowFallback: true)
        {
            MassLandDenialIds = massLandDenialIds,
            OracleTagFetchTask = fetchResult.Task,
        };
        var sut = CreateSut(
            store,
            builder,
            scryfallClient,
            new ScryfallCardMapper(new ThemeMatchingService()),
            cache);

        var firstSearch = sut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });
        await scryfallClient.OracleTagFetchStarted;
        var secondSearch = sut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });

        fetchResult.SetResult(massLandDenialIds);
        var results = await Task.WhenAll(firstSearch, secondSearch);

        results.Should().OnlyContain(searchResults => searchResults.Single().IsMassLandDenial);
        scryfallClient.OracleTagFetchCount.Should().Be(1);
    }

    [Fact]
    public async Task GetCardProfilesAsync_reuses_mass_land_denial_ids_cached_by_search_fallback()
    {
        var store = new StubMetadataStore(CreateSnapshot());
        var cache = new TestDistributedCache();
        var mapper = new ScryfallCardMapper(new ThemeMatchingService());
        var searchClient = new UnexpectedScryfallClient(allowFallback: true)
        {
            MassLandDenialIds = new HashSet<string>(["tagged-card-id"], StringComparer.OrdinalIgnoreCase),
        };
        var searchSut = CreateSut(
            store,
            new CountingSearchIndexSnapshotBuilder(),
            searchClient,
            mapper,
            cache);

        var searchResults = await searchSut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });

        var profileClient = new UnexpectedScryfallClient(allowFallback: true);
        var profileSut = CreateSut(
            store,
            new CountingSearchIndexSnapshotBuilder(),
            profileClient,
            mapper,
            cache);

        var profiles = await profileSut.GetCardProfilesAsync(["tagged-card-id"]);

        searchResults.Should().ContainSingle(result => result.IsMassLandDenial);
        profiles["tagged-card-id"].IsMassLandDenial.Should().BeTrue();
        searchClient.OracleTagFetchCount.Should().Be(1);
        profileClient.OracleTagFetchCount.Should().Be(0);
    }

    [Fact]
    public async Task GetCardProfilesAsync_retries_empty_mass_land_denial_results_and_caches_a_successful_retry()
    {
        var store = new StubMetadataStore(CreateSnapshot());
        var cache = new TestDistributedCache();
        var mapper = new ScryfallCardMapper(new ThemeMatchingService());
        var emptyResultClient = new UnexpectedScryfallClient(allowFallback: true);
        var initialSearchSut = CreateSut(
            store,
            new CountingSearchIndexSnapshotBuilder(),
            emptyResultClient,
            mapper,
            cache);

        var initialSearch = await initialSearchSut.SearchAsync(new CardSearchQueryContract { Query = "Uncatalogued Card" });

        var retryClient = new UnexpectedScryfallClient(allowFallback: true)
        {
            MassLandDenialIds = new HashSet<string>(["tagged-card-id"], StringComparer.OrdinalIgnoreCase),
        };
        var retrySut = CreateSut(
            store,
            new CountingSearchIndexSnapshotBuilder(),
            retryClient,
            mapper,
            cache);

        var retriedProfiles = await retrySut.GetCardProfilesAsync(["tagged-card-id"]);

        var cachedClient = new UnexpectedScryfallClient(allowFallback: true);
        var cachedSut = CreateSut(
            store,
            new CountingSearchIndexSnapshotBuilder(),
            cachedClient,
            mapper,
            cache);
        var cachedProfiles = await cachedSut.GetCardProfilesAsync(["tagged-card-id"]);

        initialSearch.Should().ContainSingle(result => !result.IsMassLandDenial);
        retriedProfiles["tagged-card-id"].IsMassLandDenial.Should().BeTrue();
        cachedProfiles["tagged-card-id"].IsMassLandDenial.Should().BeTrue();
        emptyResultClient.OracleTagFetchCount.Should().Be(1);
        retryClient.OracleTagFetchCount.Should().Be(1);
        cachedClient.OracleTagFetchCount.Should().Be(0);
    }

    private static CardMetadataQueryService CreateSut(
        StubMetadataStore store,
        CountingSearchIndexSnapshotBuilder builder,
        IScryfallClient? scryfallClient = null,
        IScryfallCardMapper? scryfallCardMapper = null,
        IDistributedCache? distributedCache = null) =>
        new(
            store,
            builder,
            scryfallClient ?? new UnexpectedScryfallClient(),
            scryfallCardMapper ?? new UnexpectedScryfallCardMapper(),
            distributedCache ?? new TestDistributedCache(),
            NullLogger<CardMetadataQueryService>.Instance);

    private static CardMetadataSnapshot CreateSnapshot(params CardMetadataRecord[] cards) =>
        new(
            "snapshot-v1",
            "/tmp/cards.parquet",
            DateTime.UnixEpoch,
            cards);

    private sealed class StubMetadataStore(CardMetadataSnapshot snapshot) : IParquetCardMetadataStore
    {
        public CardMetadataSnapshot Snapshot { get; set; } = snapshot;

        public Task<CardMetadataSnapshot> LoadSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Snapshot);

        public Task UpsertCardAsync(CardProfile card, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ReplaceSnapshotAsync(IEnumerable<CardProfile> cards, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CountingSearchIndexSnapshotBuilder : ISearchIndexSnapshotBuilder
    {
        private readonly SearchIndexSnapshotBuilder inner = new(Options.Create(new CardMetadataOptions
        {
            SearchIndexVersion = "search-v1",
        }));

        public int BuildCount { get; private set; }

        public SearchIndexSnapshotContract Build(CardMetadataSnapshot snapshot)
        {
            BuildCount++;
            return inner.Build(snapshot);
        }
    }

    private sealed class UnexpectedScryfallClient(bool allowFallback = false) : IScryfallClient
    {
        private readonly TaskCompletionSource<bool> oracleTagFetchStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlySet<string> MassLandDenialIds { get; init; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public Task<IReadOnlySet<string>>? OracleTagFetchTask { get; init; }

        public Task OracleTagFetchStarted => oracleTagFetchStarted.Task;

        public int OracleTagFetchCount { get; private set; }

        public Task<IReadOnlyList<string>> AutocompleteCardNamesAsync(string query, CancellationToken cancellationToken = default) =>
            allowFallback
                ? Task.FromResult<IReadOnlyList<string>>(["Tagged Card"])
                : throw new InvalidOperationException("Scryfall fallback should not be used in local-search tests.");

        public Task<IReadOnlySet<string>> FetchAllByOracleTagAsync(string tag, CancellationToken cancellationToken = default)
        {
            if (!allowFallback)
            {
                throw new InvalidOperationException("Oracle tag fetch should not be used in local-search tests.");
            }

            OracleTagFetchCount++;
            oracleTagFetchStarted.TrySetResult(true);
            return OracleTagFetchTask ?? Task.FromResult<IReadOnlySet<string>>(MassLandDenialIds);
        }

        public Task<ScryfallCardDocument?> GetCardAsync(string cardIdOrName, CancellationToken cancellationToken = default) =>
            allowFallback
                ? Task.FromResult<ScryfallCardDocument?>(CreateFallbackDocument())
                : throw new InvalidOperationException("Card lookup should not be used in local-search tests.");

        public Task<ScryfallCardDocument?> GetCardByIdAsync(string cardId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Card lookup should not be used in local-search tests.");

        public Task<ScryfallCardDocument?> GetNamedCardAsync(string exactName, CancellationToken cancellationToken = default) =>
            allowFallback
                ? Task.FromResult<ScryfallCardDocument?>(CreateFallbackDocument())
                : throw new InvalidOperationException("Card lookup should not be used in local-search tests.");

        public Task<ScryfallBulkDownloadResult?> DownloadOracleCardsAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Bulk download should not be used in local-search tests.");

        public Task<ScryfallSearchResponse> SearchCardsAsync(string query, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Search should not be used in local-search tests.");

        private static ScryfallCardDocument CreateFallbackDocument() => new()
        {
            Id = "tagged-card-id",
            Name = "Tagged Card",
            TypeLine = "Land",
        };
    }

    private sealed class UnexpectedScryfallCardMapper : IScryfallCardMapper
    {
        public CardProfile MapCardProfile(ScryfallCardDocument document) =>
            throw new InvalidOperationException("Mapping should not be used in local-search tests.");

        public CardProfile MapCardProfile(ScryfallCardDocument document, CardMetadataSource metadataSource, DateTimeOffset? lastSyncedUtc) =>
            throw new InvalidOperationException("Mapping should not be used in local-search tests.");

        public CardProfile MapCardProfile(ScryfallCardDocument document, CardMetadataSource metadataSource, DateTimeOffset? lastSyncedUtc, IReadOnlySet<string> massLandDenialIds) =>
            throw new InvalidOperationException("Mapping should not be used in local-search tests.");

        public CardSearchResultContract MapSearchResult(ScryfallCardDocument document) =>
            throw new InvalidOperationException("Mapping should not be used in local-search tests.");

        public CardSearchResultContract MapSearchResult(ScryfallCardDocument document, IReadOnlySet<string> massLandDenialIds) =>
            throw new InvalidOperationException("Mapping should not be used in local-search tests.");
    }
}
