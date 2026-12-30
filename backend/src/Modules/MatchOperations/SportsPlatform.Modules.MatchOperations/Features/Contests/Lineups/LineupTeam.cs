using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// A lineup judged: what is wrong with it, its players' roster entries now, and the rules version it was judged under with
/// whether that one asks for approval.
/// </summary>
public sealed record LineupChecked(
    IReadOnlyList<LineupProblem> Problems, IReadOnlyDictionary<Guid, Guid> EntryIds, int RulesVersion, bool RequiresApproval);

/// <summary>A side's team as a lineup needs it, on the contest's own day (S11 D7): read now, stored nowhere.</summary>
public sealed class LineupTeam(IRosters rosters, ITeamMembers members, IPeopleDirectory people, ISportDefinitions definitions, TimeProvider timeProvider)
{
    /// <summary>The whole lineup judged as things are now. A team short of starters is no problem once that was confirmed.</summary>
    public async Task<LineupChecked> CheckAsync(
        Contest contest, ContestLineup lineup, IReadOnlyList<EditionRulesView> versions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lineup);
        var check = await CheckAsync(contest, lineup.TeamId, lineup.ToSelection(), versions, cancellationToken);
        return lineup.ShortConfirmed
            ? check with { Problems = [.. check.Problems.Where(p => p.Code != MatchOperationsErrors.LineupShort.Code)] }
            : check;
    }

    /// <summary>A whole selection judged as things are now, whoever and whatever it names.</summary>
    public async Task<LineupChecked> CheckAsync(
        Contest contest, Guid teamId, LineupSelection selection, IReadOnlyList<EditionRulesView> versions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        ArgumentNullException.ThrowIfNull(selection);
        var (day, now) = (DayOf(contest), timeProvider.GetUtcNow());
        var rules = ContestRulesVersion.For(versions, contest, now);
        var definition = await ContestRulesVersion.DefinitionAsync(definitions, versions, contest, now, cancellationToken);
        var roster = await rosters.GetRosterAsync(contest.EditionId, teamId, day, cancellationToken);
        Guid[] players = [.. selection.Starters.Concat(selection.Bench).Select(p => p.PersonId)];
        var entries = await rosters.CheckEligibilityAsync(contest.EditionId, teamId, players, day, cancellationToken) ?? [];
        var problems = LineupCheck.Problems(
            selection,
            new LineupRequirements(rules.Snapshot.Values.Lineup, definition.Positions, definition.Lineup),
            new LineupFacts(
                roster?.Status,
                entries.ToDictionary(e => e.PersonId, e => e.Eligibility),
                (await people.GetSummariesAsync(players, cancellationToken)).ToDictionary(p => p.Id, p => p.Status),
                await StaffAsync(contest, teamId, cancellationToken)));
        return new LineupChecked(
            problems,
            entries.ToDictionary(e => e.PersonId, e => e.EntryId),
            rules.Version,
            rules.Snapshot.Values.Lineup.RequiresApproval);
    }

    /// <summary>The entry each person has on the team's roster that day; empty without a roster.</summary>
    public async Task<IReadOnlyDictionary<Guid, Guid>> EntriesAsync(Contest contest, Guid teamId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contest);
        var roster = await rosters.GetRosterAsync(contest.EditionId, teamId, DayOf(contest), cancellationToken);
        return roster?.Entries.ToDictionary(e => e.PersonId, e => e.EntryId) ?? [];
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
