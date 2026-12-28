using SportsPlatform.Modules.Competitions.Contracts.Stages;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary>Which of an edition's frozen rules a contest plays under (S11 D2), until its start stores it (T5).</summary>
internal static class ContestRulesVersion
{
    /// <summary>
    /// The version in force at the planned start, or the current one without a schedule. The first version froze before any
    /// fixture was published; a contest planned for an earlier instant has that one.
    /// </summary>
    public static EditionRulesView At(IReadOnlyList<EditionRulesView> versions, DateTimeOffset? startsAt) =>
        startsAt is { } start ? versions.LastOrDefault(v => v.EffectiveFrom <= start) ?? versions[0] : versions[^1];
}
