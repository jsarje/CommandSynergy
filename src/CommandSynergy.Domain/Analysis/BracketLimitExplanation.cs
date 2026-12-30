namespace CommandSynergy.Domain.Analysis;

/// <summary>
/// Represents a pass or fail explanation for an official Commander bracket limit.
/// </summary>
public sealed record BracketLimitExplanation(string Name, bool Passed, string Explanation);
