using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>A side's team as a lineup needs it, on the contest's own day (S11 D7): read now, stored nowhere.</summary>
public sealed class LineupTeam(IRosters rosters, ITeamMembers members, ISportDefinitions definitions)
{
    /// <summary>Everything that keeps the lineup from being submitted; <paramref name="people"/> has the status of everyone in it.</summary>
    public async Task<IReadOnlyList<LineupProblem>> ProblemsAsync(
        Contest contest,
        ContestLineup lineup,
        IReadOnlyList<EditionRulesView> versions,
        IReadOnlyDictionary<Guid, PersonStatus> people,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(lineup);
        var day = DayOf(contest);
        var definition = await ContestRulesVersion.DefinitionAsync(definitions, versions, contest, cancellationToken);
        var roster = await rosters.GetRosterAsync(contest.EditionId, lineup.TeamId, day, cancellationToken);
        var checks = await rosters.CheckEligibilityAsync(
            contest.EditionId, lineup.TeamId, [.. lineup.Players.Select(p => p.PersonId)], day, cancellationToken);
        return LineupCheck.Problems(
            lineup.ToSelection(),
            new LineupRequirements(ContestRulesVersion.At(versions, contest.StartsAt).Snapshot.Values.Lineup, definition.Positions, definition.Lineup),
            new LineupFacts(
                roster?.Status,
                (checks ?? []).ToDictionary(c => c.PersonId, c => c.Eligibility),
                people,
                await StaffAsync(contest, lineup.TeamId, cancellationToken)));
    }

    /// <summary>The team's active staff that day, each with their role.</summary>
    public async Task<IReadOnlySet<(Guid PersonId, string Role)>> StaffAsync(Contest contest, Guid teamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        return (await members.GetStaffAsync(teamId, DayOf(contest), cancellationToken))
            .Where(s => s.Status == MembershipStatus.Active).Select(s => (s.PersonId, s.Role)).ToHashSet();
    }

    public static DateOnly DayOf(Contest contest)
    {
        ArgumentNullException.ThrowIfNull(contest);
        return contest.LocalDate ?? throw new InvalidOperationException("A contest that can start has a day.");
    }
}
