namespace CommandSynergy.Domain.Analysis;

/// <summary>
/// Represents a pass, fail, or heuristic explanation for a December 2026 bracket expectation.
/// </summary>
public sealed record BracketLimitExplanation(string Name, bool? Passed, string Explanation);
