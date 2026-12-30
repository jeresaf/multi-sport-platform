using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary>Which of an edition's frozen rules a contest plays under (S11 D2), which its start fixes (D12).</summary>
public static class ContestRulesVersion
{
    /// <summary>
    /// The one it started under. Until then the version in force at the planned start, or the current one without a schedule. A contest that is still to start after
    /// that instant starts now at the earliest, so it has the version in force now. The first version froze before any fixture was
    /// published; a contest planned for an earlier instant has that one.
    /// </summary>
    public static EditionRulesView For(IReadOnlyList<EditionRulesView> versions, Contest contest, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contest);
        if (contest.RulesVersion is { } started)
        {
            return versions.Single(v => v.Version == started);
        }

        if (contest.StartsAt is not { } start)
        {
            return versions[^1];
        }

        var at = contest.CanStart && start < now ? now : start;
        return versions.LastOrDefault(v => v.EffectiveFrom <= at) ?? versions[0];
    }

    /// <summary>The sport definition the contest's rules pin.</summary>
    public static async Task<SportDefinition> DefinitionAsync(
        ISportDefinitions definitions, IReadOnlyList<EditionRulesView> versions, Contest contest, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sport = For(versions, contest, now).Snapshot.Sport;
        return await definitions.GetAsync(sport.Variant, sport.Version, cancellationToken)
            ?? throw new InvalidOperationException($"Frozen rules pin the unknown definition {sport.Variant} v{sport.Version}.");
    }
}
