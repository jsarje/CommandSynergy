namespace CommandSynergy.Infrastructure.CardMetadata;

/// <summary>
/// Provides the curated December 2026 Game Changer membership and bracket categories.
/// </summary>
public static class December2026BracketMetadata
{
    private static readonly HashSet<string> AddedGameChangers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Griselbrand",
        "Sylvan Primordial",
        "Entomb",
        "Demonic Consultation",
        "Tainted Pact",
        "Displacer Kitten",
        "Mana Drain",
        "Mox Opal",
        "Mox Amber",
        "Gemstone Caverns",
    };

    private static readonly HashSet<string> RemovedGameChangers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Biorhythm",
        "Coalition Victory",
        "Consecrated Sphinx",
        "Panoptic Mirror",
    };

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Categories =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Aura Shards"] = ["Disruption"],
            ["Braids, Cabal Minion"] = ["Disruption"],
            ["Cyclonic Rift"] = ["Disruption"],
            ["Drannith Magistrate"] = ["Disruption"],
            ["Farewell"] = ["Disruption"],
            ["Fierce Guardianship"] = ["Disruption"],
            ["Force of Will"] = ["Disruption"],
            ["Glacial Chasm"] = ["Disruption"],
            ["Grand Arbiter Augustin IV"] = ["Disruption"],
            ["Humility"] = ["Disruption"],
            ["Narset, Parter of Veils"] = ["Disruption"],
            ["Notion Thief"] = ["Disruption"],
            ["Opposition Agent"] = ["Disruption"],
            ["Orcish Bowmasters"] = ["Disruption"],
            ["Teferi's Protection"] = ["Disruption"],
            ["Tergrid, God of Fright"] = ["Disruption"],
            ["The Tabernacle at Pendrell Vale"] = ["Disruption"],
            ["Crop Rotation"] = ["Tutors"],
            ["Demonic Consultation"] = ["Tutors"],
            ["Demonic Tutor"] = ["Tutors"],
            ["Enlightened Tutor"] = ["Tutors"],
            ["Entomb"] = ["Tutors"],
            ["Gamble"] = ["Tutors"],
            ["Gifts Ungiven"] = ["Tutors"],
            ["Imperial Seal"] = ["Tutors"],
            ["Intuition"] = ["Tutors"],
            ["Mystical Tutor"] = ["Tutors"],
            ["Natural Order"] = ["Tutors"],
            ["Survival of the Fittest"] = ["Tutors"],
            ["Tainted Pact"] = ["Tutors", "Combo Pieces"],
            ["Vampiric Tutor"] = ["Tutors"],
            ["Worldly Tutor"] = ["Tutors"],
            ["Bolas's Citadel"] = ["Resource Advantage"],
            ["Field of the Dead"] = ["Resource Advantage"],
            ["Griselbrand"] = ["Resource Advantage"],
            ["Jeska's Will"] = ["Resource Advantage"],
            ["Mana Drain"] = ["Resource Advantage"],
            ["Necropotence"] = ["Resource Advantage"],
            ["Rhystic Study"] = ["Resource Advantage"],
            ["Seedborn Muse"] = ["Resource Advantage"],
            ["Smothering Tithe"] = ["Resource Advantage"],
            ["Sylvan Primordial"] = ["Resource Advantage"],
            ["The One Ring"] = ["Resource Advantage"],
            ["Ancient Tomb"] = ["Permanent Fast Mana"],
            ["Chrome Mox"] = ["Permanent Fast Mana"],
            ["Gaea's Cradle"] = ["Permanent Fast Mana"],
            ["Gemstone Caverns"] = ["Permanent Fast Mana"],
            ["Grim Monolith"] = ["Permanent Fast Mana"],
            ["Lion's Eye Diamond"] = ["Permanent Fast Mana"],
            ["Mana Vault"] = ["Permanent Fast Mana"],
            ["Mishra's Workshop"] = ["Permanent Fast Mana"],
            ["Mox Amber"] = ["Permanent Fast Mana"],
            ["Mox Diamond"] = ["Permanent Fast Mana"],
            ["Mox Opal"] = ["Permanent Fast Mana"],
            ["Serra's Sanctum"] = ["Permanent Fast Mana"],
            ["Ad Nauseam"] = ["Combo Pieces"],
            ["Displacer Kitten"] = ["Combo Pieces"],
            ["Thassa's Oracle"] = ["Combo Pieces"],
            ["Underworld Breach"] = ["Combo Pieces"],
        };

    private static readonly HashSet<string> PermanentFastManaNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ancient Tomb",
        "Chrome Mox",
        "Gaea's Cradle",
        "Gemstone Caverns",
        "Grim Monolith",
        "Lion's Eye Diamond",
        "Mana Vault",
        "Mishra's Workshop",
        "Mox Amber",
        "Mox Diamond",
        "Mox Opal",
        "Serra's Sanctum",
        "Sol Ring",
    };

    /// <summary>
    /// Applies pinned December 2026 membership when present, otherwise preserving Scryfall membership.
    /// </summary>
    public static bool ResolveGameChangerMembership(string cardName, bool scryfallMembership)
    {
        if (AddedGameChangers.Contains(cardName))
        {
            return true;
        }

        if (RemovedGameChangers.Contains(cardName))
        {
            return false;
        }

        return scryfallMembership;
    }

    /// <summary>
    /// Resolves app-owned bracket categories for a named card.
    /// </summary>
    public static IReadOnlyList<string> ResolveBracketCategories(string cardName) =>
        Categories.TryGetValue(cardName, out var categories)
            ? categories
            : Array.Empty<string>();

    /// <summary>
    /// Resolves whether a card is permanent fast mana for bracket counting.
    /// </summary>
    public static bool IsPermanentFastMana(string cardName) =>
        PermanentFastManaNames.Contains(cardName);
}
