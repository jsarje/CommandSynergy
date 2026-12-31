using System.Globalization;
using System.Text.Json;

namespace CommandSynergy.Application.Decks.Portability;

/// <summary>
/// Applies the duplicate-name choices used by deck imports and account migration.
/// </summary>
public static class ImportedDeckDuplicateResolver
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Replaces an existing deck with incoming content while retaining its stable ID and name.
    /// </summary>
    public static ImportedDeckRecord UpdateExisting(
        ImportedDeckRecord incomingDeck,
        ImportedDeckRecord existingDeck)
    {
        ArgumentNullException.ThrowIfNull(incomingDeck);
        ArgumentNullException.ThrowIfNull(existingDeck);

        return incomingDeck with
        {
            ImportedDeckId = existingDeck.ImportedDeckId,
            Name = existingDeck.Name,
            LastOpenedUtc = existingDeck.LastOpenedUtc,
            NormalizedDeck = incomingDeck.NormalizedDeck with { DeckName = existingDeck.Name },
        };
    }

    /// <summary>
    /// Renames an incoming deck to the next available numbered copy name.
    /// </summary>
    public static ImportedDeckRecord KeepSeparateCopy(
        ImportedDeckRecord incomingDeck,
        IEnumerable<string> existingNames)
    {
        ArgumentNullException.ThrowIfNull(incomingDeck);
        var copyName = GetNextAvailableCopyName(incomingDeck.Name, existingNames);

        return incomingDeck with
        {
            Name = copyName,
            NormalizedDeck = incomingDeck.NormalizedDeck with { DeckName = copyName },
        };
    }

    /// <summary>
    /// Gets the next numbered copy name that does not match an existing name.
    /// </summary>
    public static string GetNextAvailableCopyName(string baseName, IEnumerable<string> existingNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        ArgumentNullException.ThrowIfNull(existingNames);

        var names = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var suffix = 1; ; suffix++)
        {
            var candidateName = string.Create(CultureInfo.InvariantCulture, $"{baseName} {suffix:000}");
            if (!names.Contains(candidateName))
            {
                return candidateName;
            }
        }
    }

    /// <summary>
    /// Compares normalized deck content without considering deck names or collection order.
    /// </summary>
    public static bool HasSameNormalizedContent(
        PortableDeckSnapshot first,
        PortableDeckSnapshot second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        return string.Equals(
            SerializeNormalizedContent(first),
            SerializeNormalizedContent(second),
            StringComparison.Ordinal);
    }

    private static string SerializeNormalizedContent(PortableDeckSnapshot snapshot)
    {
        var normalized = snapshot with
        {
            DeckName = string.Empty,
            CommanderCardIds = snapshot.CommanderCardIds
                .Select(static cardId => cardId.ToUpperInvariant())
                .OrderBy(static cardId => cardId, StringComparer.Ordinal)
                .ToArray(),
            CompanionCardId = snapshot.CompanionCardId?.ToUpperInvariant(),
            Entries = snapshot.Entries
                .Select(static entry => entry with
                {
                    ColorIdentity = entry.ColorIdentity
                        .Select(static color => color.ToUpperInvariant())
                        .OrderBy(static color => color, StringComparer.Ordinal)
                        .ToArray(),
                    SectionId = entry.SectionId.ToLowerInvariant(),
                })
                .OrderBy(
                    static entry => JsonSerializer.Serialize(entry.ToContract(), SerializerOptions),
                    StringComparer.Ordinal)
                .ToArray(),
            Sections = snapshot.Sections
                .Select(static section => section with { SectionId = section.SectionId.ToLowerInvariant() })
                .OrderBy(static section => section.SectionId, StringComparer.Ordinal)
                .ThenBy(static section => section.SortOrder)
                .ThenBy(static section => section.DisplayName, StringComparer.Ordinal)
                .ToArray(),
        };

        return JsonSerializer.Serialize(normalized.ToContract(), SerializerOptions);
    }
}
