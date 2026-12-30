namespace CommandSynergy.Domain.Analysis;

/// <summary>
/// Resolves the minimum Commander bracket from December 2026 official limits.
/// </summary>
public sealed class BracketEngine : IBracketEngine
{
    /// <summary>
    /// Calculates a bracket assessment from the supplied normalized bracket inputs.
    /// </summary>
    public BracketAssessment Calculate(BracketResolutionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Factors);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Summary);

        var orderedFactors = input.Factors
            .OrderByDescending(factor => factor.Weight)
            .ThenBy(factor => factor.Category, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var totalWeight = orderedFactors.Sum(factor => factor.Weight);
        var bracketLevel = ResolveBracketLevel(input);
        var clampedLevel = Math.Clamp(bracketLevel, input.MinimumBracketLevel, input.MaximumBracketLevel);

        var assessment = new BracketAssessment(
            clampedLevel,
            totalWeight,
            orderedFactors,
            input.Summary,
            DateTimeOffset.UtcNow);

        return assessment with
        {
            LimitExplanations = BuildLimitExplanations(input, clampedLevel),
        };
    }

    private static int ResolveBracketLevel(BracketResolutionInput input)
    {
        var hasTwoCardCombo = input.EarlyTwoCardComboCount > 0 || input.LateTwoCardComboCount > 0;
        var hasBracketDefiningSignal = input.GameChangerCount > 0
            || input.PermanentFastManaGameChangerCount > 0
            || input.MassLandDenialCount > 0
            || input.ExtraTurnCount > 0
            || hasTwoCardCombo
            || input.InfiniteComboCount > 0;

        if (!hasBracketDefiningSignal)
        {
            if (input.HasAnySynergy || input.HasMeaningfulSynergy || input.CommanderSpecificHitCount > 0)
            {
                return 2;
            }

            return 1;
        }

        if (input.MassLandDenialCount > 0
            || input.InfiniteComboCount > 0
            || input.GameChangerCount > 6
            || input.PermanentFastManaGameChangerCount > 3)
        {
            return 5;
        }

        if (input.PermanentFastManaGameChangerCount > 0
            || input.GameChangerCount > 3
            || input.ExtraTurnCount > 0
            || hasTwoCardCombo)
        {
            return 4;
        }

        if (input.GameChangerCount > 0)
        {
            return 3;
        }

        return 4;
    }

    private static IReadOnlyList<BracketLimitExplanation> BuildLimitExplanations(
        BracketResolutionInput input,
        int bracketLevel)
    {
        var twoCardComboCount = input.EarlyTwoCardComboCount + input.LateTwoCardComboCount;

        return
        [
            new BracketLimitExplanation(
                "Game Changers",
                bracketLevel switch
                {
                    1 => input.GameChangerCount == 0,
                    2 => input.GameChangerCount == 0,
                    3 => input.GameChangerCount <= 3,
                    4 => input.GameChangerCount <= 6,
                    _ => true,
                },
                bracketLevel == 5
                    ? $"{input.GameChangerCount} Game Changer(s). Unlimited has no Game Changer limit."
                    : $"{input.GameChangerCount} Game Changer(s)."),
            new BracketLimitExplanation(
                "Permanent Fast Mana",
                bracketLevel switch
                {
                    1 => input.PermanentFastManaGameChangerCount == 0,
                    2 => input.PermanentFastManaGameChangerCount == 0,
                    3 => input.PermanentFastManaGameChangerCount == 0,
                    4 => input.PermanentFastManaGameChangerCount <= 3,
                    _ => true,
                },
                $"{input.PermanentFastManaGameChangerCount} permanent fast mana Game Changer(s). Sol Ring does not count."),
            new BracketLimitExplanation(
                "Extra-Turn Intent",
                input.ExtraTurnCount == 0 || bracketLevel >= 4,
                input.ExtraTurnCount == 0
                    ? "No extra-turn intent detected."
                    : $"{input.ExtraTurnCount} card(s) with extra-turn intent detected. This is a heuristic, not an official intent classification."),
            new BracketLimitExplanation(
                "Two-Card Combos",
                twoCardComboCount == 0 || bracketLevel >= 4,
                twoCardComboCount == 0
                    ? "No two-card combo detected."
                    : $"{twoCardComboCount} two-card combo(s) detected. Combo intent remains a deck heuristic."),
            new BracketLimitExplanation(
                "Mass Land Denial",
                input.MassLandDenialCount == 0 || bracketLevel == 5,
                input.MassLandDenialCount == 0
                    ? "No mass land denial card detected."
                    : $"{input.MassLandDenialCount} mass land denial card(s) detected."),
        ];
    }
}
