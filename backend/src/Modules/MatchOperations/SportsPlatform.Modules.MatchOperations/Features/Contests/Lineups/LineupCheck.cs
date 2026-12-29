using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>
/// One thing wrong with a lineup (S11 D7): an error code, and where it is in the lineup as saved (<c>starters[0].personId</c>;
/// <c>roster</c> for the team's roster). <c>subject</c> is the position, group or special role a count is about, with how many there
/// are (<c>count</c>) and the limit it breaks.
/// </summary>
public sealed record LineupProblem(
    [property: PersonalData(PersonalDataClass.Internal)] string Code,
    [property: PersonalData(PersonalDataClass.Internal)] string Field,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? PersonId = null,
    [property: PersonalData(PersonalDataClass.Internal)] string? Subject = null,
    [property: PersonalData(PersonalDataClass.Internal)] int? Count = null,
    [property: PersonalData(PersonalDataClass.Internal)] int? Min = null,
    [property: PersonalData(PersonalDataClass.Internal)] int? Max = null);

/// <summary>What a whole lineup must meet: the frozen rules' numbers, and the sport's positions and special roles.</summary>
public sealed record LineupRequirements(RulesetLineup Rules, IReadOnlyList<PositionDefinition> Positions, LineupDefinition Sport);

/// <summary>
/// The team on the contest's day: its roster's status (null without one), the eligibility of those on it, people's own status,
/// and who is active staff in which role.
/// </summary>
public sealed record LineupFacts(
    RosterState? Roster,
    IReadOnlyDictionary<Guid, RosterEligibilityState> OnRoster,
    IReadOnlyDictionary<Guid, PersonStatus> People,
    IReadOnlySet<(Guid PersonId, string Role)> Staff);

/// <summary>Whether a lineup may be submitted (S11 D7): every problem at once, none when it may. Reads nothing itself.</summary>
public static class LineupCheck
{
    public static IReadOnlyList<LineupProblem> Problems(LineupSelection lineup, LineupRequirements requirements, LineupFacts facts)
    {
        ArgumentNullException.ThrowIfNull(lineup);
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(facts);
        var problems = new List<LineupProblem>();
        if (facts.Roster is not (RosterState.Approved or RosterState.Locked))
        {
            problems.Add(new(MatchOperationsErrors.LineupRosterNotApproved.Code, "roster"));
        }

        Counts(lineup, requirements, problems);
        Positions(lineup.Starters, requirements, problems);
        foreach (var role in requirements.Sport.SpecialRoles)
        {
            var holders = lineup.Starters.Count(p => p.SpecialRoles.Contains(role, StringComparer.Ordinal));
            if (holders != 1)
            {
                problems.Add(new(MatchOperationsErrors.LineupSpecialRoleNotOne.Code, "starters", Subject: role, Count: holders, Min: 1, Max: 1));
            }
        }

        Players(lineup.Starters, "starters", requirements, facts, problems);
        Players(lineup.Bench, "bench", requirements, facts, problems);
        problems.AddRange(lineup.Staff.Index()
            .Where(s => !facts.Staff.Contains((s.Item.PersonId, s.Item.Role)))
            .Select(s => new LineupProblem(MatchOperationsErrors.LineupStaffNotAtTeam.Code, $"staff[{s.Index}]", s.Item.PersonId)));
        return problems;
    }

    private static void Counts(LineupSelection lineup, LineupRequirements requirements, List<LineupProblem> problems)
    {
        var (starters, asked) = (lineup.Starters.Count, requirements.Rules.Starters);
        if (starters > asked)
        {
            problems.Add(new(MatchOperationsErrors.LineupStartersTooMany.Code, "starters", Count: starters, Max: asked));
        }
        else if (starters < asked)
        {
            // Q97: a short team may play, once someone says so, with as many as the sport needs to go on.
            var shortTeam = requirements.Sport.MinimumPlayersToContinue is { } least && starters >= least;
            problems.Add(new(
                shortTeam ? MatchOperationsErrors.LineupShort.Code : MatchOperationsErrors.LineupStartersTooFew.Code,
                "starters",
                Count: starters,
                Min: asked));
        }

        if (lineup.Bench.Count > requirements.Rules.BenchMax)
        {
            problems.Add(new(MatchOperationsErrors.LineupBenchTooMany.Code, "bench", Count: lineup.Bench.Count, Max: requirements.Rules.BenchMax));
        }
    }

    /// <summary>A limit is on a position's code or a group's; a starter without a position counts towards none.</summary>
    private static void Positions(IReadOnlyList<SelectedPlayer> starters, LineupRequirements requirements, List<LineupProblem> problems)
    {
        var groups = requirements.Positions.ToDictionary(p => p.Code, p => p.Group, StringComparer.Ordinal);
        foreach (var (subject, range) in requirements.Rules.Positions.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var count = starters.Count(p => p.Position is { } code && (code == subject || groups.GetValueOrDefault(code) == subject));
            if (count < range.Min || count > range.Max)
            {
                problems.Add(new(MatchOperationsErrors.LineupPositionCount.Code, "starters", Subject: subject, Count: count, Min: range.Min, Max: range.Max));
            }
        }
    }

    private static void Players(
        IReadOnlyList<SelectedPlayer> players, string list, LineupRequirements requirements, LineupFacts facts, List<LineupProblem> problems)
    {
        foreach (var (index, player) in players.Index())
        {
            var at = $"{list}[{index}]";
            if (!facts.OnRoster.TryGetValue(player.PersonId, out var eligibility))
            {
                problems.Add(new(MatchOperationsErrors.LineupPlayerNotOnRoster.Code, $"{at}.personId", player.PersonId));
            }
            else if (eligibility == RosterEligibilityState.Ineligible)
            {
                problems.Add(new(MatchOperationsErrors.LineupPlayerIneligible.Code, $"{at}.personId", player.PersonId));
            }

            if (facts.People.TryGetValue(player.PersonId, out var status) && status != PersonStatus.Active)
            {
                problems.Add(new(MatchOperationsErrors.LineupPlayerNotActive.Code, $"{at}.personId", player.PersonId));
            }

            // Codes were the sport's when saved; amended rules may pin another version of it.
            if (player.Position is { } position && requirements.Positions.All(p => p.Code != position))
            {
                problems.Add(new(MatchOperationsErrors.LineupPositionUnknown.Code, $"{at}.position", player.PersonId));
            }

            if (player.SpecialRoles.Except(requirements.Sport.SpecialRoles, StringComparer.Ordinal).Any())
            {
                problems.Add(new(MatchOperationsErrors.LineupSpecialRoleUnknown.Code, $"{at}.specialRoles", player.PersonId));
            }
        }
    }
}
