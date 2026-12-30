using CommandSynergy.Domain.Analysis;
using FluentAssertions;

namespace CommandSynergy.Domain.Tests.Analysis;

public sealed class BracketEngineTests
{
    private readonly BracketEngine sut = new();

    [Fact]
    public void Calculate_preserves_bracket_one_for_a_plain_deck_without_synergy()
    {
        var assessment = sut.Calculate(CreateInput(
            [],
            effectiveSynergyScore: 0m,
            qualitativeLabel: "Unfocused",
            commanderSpecificHitCount: 0,
            hasMeaningfulSynergy: false,
            hasAnySynergy: false,
            levelThresholds: [100m, 200m, 300m, 400m, 500m]));

        assessment.BracketLevel.Should().Be(1);
        assessment.OfficialName.Should().Be("Exhibition");
    }

    [Fact]
    public void Calculate_preserves_bracket_two_for_a_plain_deck_with_synergy()
    {
        var assessment = sut.Calculate(CreateInput(
            [],
            effectiveSynergyScore: 67m,
            qualitativeLabel: "Focused",
            commanderSpecificHitCount: 1,
            hasMeaningfulSynergy: true,
            hasAnySynergy: true,
            levelThresholds: [100m, 200m, 300m, 400m, 500m]));

        assessment.BracketLevel.Should().Be(2);
        assessment.OfficialName.Should().Be("Battlecruiser");
    }

    [Theory]
    [InlineData(1, 0, 3, "Clash")]
    [InlineData(3, 0, 3, "Clash")]
    [InlineData(4, 0, 4, "High-Power")]
    [InlineData(6, 3, 4, "High-Power")]
    public void Calculate_applies_game_changer_limits(
        int gameChangerCount,
        int permanentFastManaGameChangerCount,
        int expectedLevel,
        string expectedName)
    {
        var assessment = sut.Calculate(CreateInput(
            [],
            gameChangerCount: gameChangerCount,
            permanentFastManaGameChangerCount: permanentFastManaGameChangerCount,
            levelThresholds: [100m, 200m, 300m, 400m, 500m]));

        assessment.BracketLevel.Should().Be(expectedLevel);
        assessment.OfficialName.Should().Be(expectedName);
    }

    [Theory]
    [InlineData(7, 0, 0)]
    [InlineData(6, 4, 0)]
    [InlineData(3, 0, 1)]
    public void Calculate_returns_unlimited_for_signals_outside_lower_bracket_limits(
        int gameChangerCount,
        int permanentFastManaGameChangerCount,
        int massLandDenialCount)
    {
        var assessment = sut.Calculate(CreateInput(
            [],
            gameChangerCount: gameChangerCount,
            permanentFastManaGameChangerCount: permanentFastManaGameChangerCount,
            massLandDenialCount: massLandDenialCount,
            levelThresholds: [100m, 200m, 300m, 400m, 500m]));

        assessment.BracketLevel.Should().Be(5);
        assessment.OfficialName.Should().Be("Unlimited");
    }

    [Fact]
    public void Calculate_does_not_escalate_one_extra_turn_card()
    {
        var extraTurn = sut.Calculate(CreateInput([], extraTurnCount: 1));

        extraTurn.BracketLevel.Should().Be(2);
        extraTurn.OfficialName.Should().Be("Battlecruiser");
    }

    [Fact]
    public void Calculate_escalates_two_extra_turn_cards_to_high_power()
    {
        var extraTurn = sut.Calculate(CreateInput([], extraTurnCount: 2));

        extraTurn.BracketLevel.Should().Be(4);
        extraTurn.OfficialName.Should().Be("High-Power");
    }

    [Fact]
    public void Calculate_does_not_escalate_detected_two_card_combos()
    {
        var combo = sut.Calculate(CreateInput(
            [],
            earlyTwoCardComboCount: 1,
            effectiveSynergyScore: 35m,
            qualitativeLabel: "Developing",
            commanderSpecificHitCount: 1,
            hasMeaningfulSynergy: true,
            hasAnySynergy: true));

        combo.BracketLevel.Should().Be(2);
        combo.OfficialName.Should().Be("Battlecruiser");
    }

    [Fact]
    public void Calculate_does_not_escalate_detected_infinite_combos()
    {
        var assessment = sut.Calculate(CreateInput([], infiniteComboCount: 1));

        assessment.BracketLevel.Should().Be(2);
        assessment.OfficialName.Should().Be("Battlecruiser");
    }

    [Fact]
    public void Calculate_returns_limit_explanations_for_unlimited_signals()
    {
        var assessment = sut.Calculate(CreateInput(
            [],
            gameChangerCount: 7,
            permanentFastManaGameChangerCount: 4,
            massLandDenialCount: 1,
            extraTurnCount: 2,
            earlyTwoCardComboCount: 1));

        assessment.LimitExplanations.Should().Contain(limit =>
            limit.Name == "Game Changers"
            && limit.Passed == true);
        assessment.LimitExplanations.Should().Contain(limit =>
            limit.Name == "Permanent Fast Mana"
            && limit.Passed == true);
        assessment.LimitExplanations.Should().Contain(limit =>
            limit.Name == "Mass Land Denial"
            && limit.Passed == true);
        assessment.LimitExplanations.Should().Contain(limit =>
            limit.Name == "Extra-Turn Intent"
            && limit.Passed == true);
        assessment.LimitExplanations.Should().Contain(limit =>
            limit.Name == "Two-Card Combos"
            && limit.Passed == null);
    }

    private static BracketResolutionInput CreateInput(
        IReadOnlyList<BracketFactor> factors,
        IReadOnlyList<decimal>? levelThresholds = null,
        int gameChangerCount = 0,
        int massLandDenialCount = 0,
        int extraTurnCount = 0,
        int earlyTwoCardComboCount = 0,
        int lateTwoCardComboCount = 0,
        int infiniteComboCount = 0,
        int permanentFastManaGameChangerCount = 0,
        decimal effectiveSynergyScore = 35m,
        string qualitativeLabel = "Developing",
        int commanderSpecificHitCount = 1,
        bool hasMeaningfulSynergy = true,
        bool hasAnySynergy = true) => new(
            factors,
            levelThresholds ?? [0m, 5m, 10m, 15m, 20m],
            1,
            5,
            "Bracket summary",
            gameChangerCount,
            permanentFastManaGameChangerCount,
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            massLandDenialCount,
            extraTurnCount,
            earlyTwoCardComboCount,
            lateTwoCardComboCount,
            infiniteComboCount,
            effectiveSynergyScore,
            qualitativeLabel,
            commanderSpecificHitCount,
            hasMeaningfulSynergy,
            hasAnySynergy);
}