using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>What keeps a lineup from being submitted (S11 D7), for football's numbers and a made-up sport's.</summary>
public sealed class LineupCheckTests
{
    private static readonly LineupRequirements _football = new(
        new RulesetLineup(11, 9, RequiresApproval: false, new Dictionary<string, CountRange> { ["GK"] = new(1, 1) }),
        [new("GK", "Goalkeeper", "GOALKEEPER"), new("CB", "Centre-back", "DEFENDER"), new("ST", "Striker", "FORWARD")],
        new LineupDefinition(11, 9) { SpecialRoles = ["CAPTAIN"], MinimumPlayersToContinue = 7 });

    // Limits by group, two special roles, and no team shorter than three.
    private static readonly LineupRequirements _testhoop = new(
        new RulesetLineup(3, 2, RequiresApproval: true, new Dictionary<string, CountRange> { ["BACKCOURT"] = new(1, 2) }),
        [new("TH_GUARD", "Guard", "BACKCOURT"), new("TH_LEAD", "Lead", "BACKCOURT"), new("TH_FORWARD", "Forward", "FRONTCOURT")],
        new LineupDefinition(3, 2) { SpecialRoles = ["CAPTAIN", "CALLER"] });

    [Fact]
    public void A_whole_lineup_has_no_problems()
    {
        Check(_football, Eleven(), Players(9)).ShouldBeEmpty();
        Check(_testhoop, [Player("TH_GUARD", "CAPTAIN", "CALLER"), Player("TH_LEAD"), Player(null)], Players(2)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(12, "LINEUP_STARTERS_TOO_MANY")]
    [InlineData(11, null)]
    [InlineData(10, "LINEUP_SHORT")]
    [InlineData(7, "LINEUP_SHORT")]
    [InlineData(6, "LINEUP_STARTERS_TOO_FEW")]
    public void A_short_team_needs_a_word_down_to_the_sport_s_minimum(int starters, string? code)
    {
        List<SelectedPlayer> players = [Player("GK", "CAPTAIN"), .. Players(starters - 1)];

        var problems = Check(_football, players);

        problems.Select(p => p.Code).ShouldBe(code is null ? [] : [code]);
        problems.ShouldAllBe(p => p.Field == "starters" && p.Count == starters && (p.Min ?? p.Max) == 11);
    }

    [Fact]
    public void Without_a_minimum_in_the_sport_no_team_is_short() =>
        Codes(Check(_testhoop, [Player("TH_GUARD", "CAPTAIN", "CALLER"), Player(null)])).ShouldBe(["LINEUP_STARTERS_TOO_FEW"]);

    [Fact]
    public void Limits_count_starters_by_code_or_group_and_special_roles_have_one_starter()
    {
        var hoop = Check(_testhoop, [Player("TH_GUARD", "CAPTAIN"), Player("TH_LEAD", "CAPTAIN"), Player("TH_GUARD")], [Player("TH_FORWARD", "CALLER")]);
        hoop.ShouldBe(
        [
            new("LINEUP_POSITION_COUNT", "starters", Subject: "BACKCOURT", Count: 3, Min: 1, Max: 2),
            new("LINEUP_SPECIAL_ROLE_NOT_ONE", "starters", Subject: "CAPTAIN", Count: 2, Min: 1, Max: 1),
            new("LINEUP_SPECIAL_ROLE_NOT_ONE", "starters", Subject: "CALLER", Count: 0, Min: 1, Max: 1),
        ]);

        // A goalkeeper on the bench is no starter's, and a starter without a position counts for none.
        Check(_football, [Player(null, "CAPTAIN"), .. Players(10)], [Player("GK")])
            .ShouldBe([new("LINEUP_POSITION_COUNT", "starters", Subject: "GK", Count: 0, Min: 1, Max: 1)]);
    }

    [Fact]
    public void Changed_rules_change_the_answer()
    {
        Check(_football, Eleven(), Players(8)).ShouldBeEmpty();

        var fewer = _football with { Rules = _football.Rules with { BenchMax = 7, Positions = new Dictionary<string, CountRange>() } };
        Check(fewer, Eleven(), Players(8)).ShouldBe([new("LINEUP_BENCH_TOO_MANY", "bench", Count: 8, Max: 7)]);
        Codes(Check(_football with { Sport = _football.Sport with { SpecialRoles = [] } }, Eleven())).ShouldBe(["LINEUP_SPECIAL_ROLE_UNKNOWN"]);
        Codes(Check(_football with { Positions = [new("GK", "Goalkeeper", "GOALKEEPER")] }, [Player("GK", "CAPTAIN"), Player("ST"), .. Players(9)]))
            .ShouldBe(["LINEUP_POSITION_UNKNOWN"]);
    }

    [Theory]
    [InlineData(RosterState.Approved, true)]
    [InlineData(RosterState.Locked, true)]
    [InlineData(RosterState.Draft, false)]
    [InlineData(RosterState.Submitted, false)]
    [InlineData(RosterState.Reopened, false)]
    [InlineData(null, false)]
    public void The_roster_is_approved(RosterState? state, bool good) =>
        Problems(_football, new(Eleven(), [], []), f => f with { Roster = state })
            .ShouldBe(good ? [] : [new LineupProblem("LINEUP_ROSTER_NOT_APPROVED", "roster")]);

    [Fact]
    public void Everyone_who_can_t_be_in_it_is_answered_at_once()
    {
        var (starters, bench) = (Eleven(), Players(4));
        var (coach, left) = (new SelectedStaff(Guid.CreateVersion7(), "HEAD_COACH"), new SelectedStaff(Guid.CreateVersion7(), "HEAD_COACH"));

        var problems = Problems(_football, new(starters, bench, [coach, left]), f => f with
        {
            OnRoster = f.OnRoster.Where(p => p.Key != starters[1].PersonId).Select(p => KeyValuePair.Create(p.Key, StateOf(p.Key)))
                .ToDictionary(),
            People = f.People.ToDictionary(p => p.Key, p => p.Key == bench[3].PersonId || p.Key == starters[1].PersonId ? PersonStatus.Inactive : p.Value),
            Staff = new HashSet<(Guid, string)> { (coach.PersonId, "HEAD_COACH"), (left.PersonId, "KIT_MANAGER") },
        });

        problems.ShouldBe(
        [
            new("LINEUP_PLAYER_NOT_ON_ROSTER", "starters[1].personId", starters[1].PersonId),
            new("LINEUP_PLAYER_NOT_ACTIVE", "starters[1].personId", starters[1].PersonId),
            new("LINEUP_PLAYER_INELIGIBLE", "bench[0].personId", bench[0].PersonId),
            new("LINEUP_PLAYER_NOT_ACTIVE", "bench[3].personId", bench[3].PersonId),
            new("LINEUP_STAFF_NOT_AT_TEAM", "staff[1]", left.PersonId),
        ]);

        // Conditional and overridden ones may play.
        RosterEligibilityState StateOf(Guid person) =>
            person == bench[0].PersonId ? RosterEligibilityState.Ineligible
            : person == bench[1].PersonId ? RosterEligibilityState.Conditional
            : person == bench[2].PersonId ? RosterEligibilityState.Overridden
            : RosterEligibilityState.Eligible;
    }

    private static List<SelectedPlayer> Eleven() => [Player("GK", "CAPTAIN"), .. Players(10)];

    private static List<SelectedPlayer> Players(int count) => [.. Enumerable.Range(0, count).Select(_ => Player(null))];

    private static SelectedPlayer Player(string? position, params string[] roles) => new(Guid.CreateVersion7(), Guid.CreateVersion7(), null, position, roles);

    private static List<string> Codes(IEnumerable<LineupProblem> problems) => [.. problems.Select(p => p.Code)];

    private static IReadOnlyList<LineupProblem> Check(
        LineupRequirements requirements, IReadOnlyList<SelectedPlayer> starters, IReadOnlyList<SelectedPlayer>? bench = null) =>
        Problems(requirements, new(starters, bench ?? [], []), facts => facts);

    /// <summary>Checked against a team where everything is in order but for <paramref name="change"/>.</summary>
    private static IReadOnlyList<LineupProblem> Problems(LineupRequirements requirements, LineupSelection lineup, Func<LineupFacts, LineupFacts> change)
    {
        List<Guid> people = [.. lineup.Starters.Concat(lineup.Bench).Select(p => p.PersonId)];
        return LineupCheck.Problems(lineup, requirements, change(new LineupFacts(
            RosterState.Approved,
            people.ToDictionary(p => p, _ => RosterEligibilityState.Eligible),
            people.ToDictionary(p => p, _ => PersonStatus.Active),
            lineup.Staff.Select(s => (s.PersonId, s.Role)).ToHashSet())));
    }
}
