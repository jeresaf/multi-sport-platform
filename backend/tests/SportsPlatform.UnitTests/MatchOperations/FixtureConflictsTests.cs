using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>The conflicts of S10 D10: each code with its severity, and the edges of the policy's gaps.</summary>
public sealed class FixtureConflictsTests
{
    private const string _variant = "FOOTBALL_11";

    private static readonly DateTimeOffset _kickOff = new(2027, 2, 6, 11, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly _start = new(2027, 2, 6);
    private static readonly DateOnly _end = new(2027, 11, 27);
    private static readonly Guid _draw = Guid.CreateVersion7();
    private static readonly Guid _swifts = Guid.CreateVersion7();
    private static readonly Guid _kestrels = Guid.CreateVersion7();
    private static readonly VenueSummary _stadium = Venue(VenueStatus.Active, _variant);

    // Contests take 90 minutes; the other starts this long after (or before) the first.
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(89, 0, true)]
    [InlineData(90, 0, false)]
    [InlineData(-89, 0, true)]
    [InlineData(-90, 0, false)]
    [InlineData(149, 60, true)]
    [InlineData(150, 60, false)]
    [InlineData(-149, 60, true)]
    [InlineData(-150, 60, false)]
    public void Two_contests_clash_when_less_than_the_gap_apart(int startsAfter, int gap, bool clash)
    {
        var (first, second) = (At(0, null, _swifts), At(startsAfter, null, _swifts));
        var (placed, alsoPlaced) = (At(0, _stadium.Id), At(startsAfter, _stadium.Id));

        // Each gap is its own rule's: the other rule's is none.
        Find([first], [first, second], new(ConflictHandling.Refuse, gap, ConflictHandling.Warn, 0))
            .ShouldBe(clash ? [new(FixtureConflictCode.EntrantOverlap, ConflictHandling.Refuse, second.ContestId)] : []);
        Find([placed], [placed, alsoPlaced], new(ConflictHandling.Refuse, 0, ConflictHandling.Warn, gap))
            .ShouldBe(clash ? [new(FixtureConflictCode.VenueOverlap, ConflictHandling.Warn, alsoPlaced.ContestId)] : []);
    }

    [Fact]
    public void A_clash_has_its_rule_s_severity_and_the_same_two_teams_make_one()
    {
        var fixture = At(0, _stadium.Id, _swifts, _kestrels);
        var other = At(30, _stadium.Id, _kestrels, _swifts);

        Find([fixture], [other], new(ConflictHandling.Warn, 0, ConflictHandling.Refuse, 0)).ShouldBe(
        [
            new(FixtureConflictCode.EntrantOverlap, ConflictHandling.Warn, other.ContestId),
            new(FixtureConflictCode.VenueOverlap, ConflictHandling.Refuse, other.ContestId),
        ]);
    }

    [Fact]
    public void Different_teams_and_venues_and_undated_contests_never_clash()
    {
        var fixture = At(0, _stadium.Id, _swifts);
        var elsewhere = At(0, Guid.CreateVersion7(), _kestrels);
        var undated = fixture with { ContestId = Guid.CreateVersion7(), StartsAt = null, PlannedEndAt = null, LocalDate = null };

        Find([fixture], [elsewhere, undated]).ShouldBeEmpty();
        Find([undated], [fixture]).ShouldBeEmpty();
    }

    // Also without a date: the venue is wrong whenever the fixture is played.
    [Theory]
    [InlineData(VenueStatus.Active, _variant, null)]
    [InlineData(VenueStatus.TemporarilyUnavailable, _variant, FixtureConflictCode.VenueUnavailable)]
    [InlineData(VenueStatus.Closed, _variant, FixtureConflictCode.VenueUnavailable)]
    [InlineData(VenueStatus.Archived, _variant, FixtureConflictCode.VenueUnavailable)]
    [InlineData(VenueStatus.Active, "NETBALL", FixtureConflictCode.VenueVariantUnlisted)]
    [InlineData(VenueStatus.Active, null, FixtureConflictCode.VenueVariantUnlisted)]
    public void A_venue_that_can_t_be_used_or_doesn_t_list_the_sport_is_flagged(VenueStatus status, string? supported, FixtureConflictCode? expected)
    {
        var venue = Venue(status, supported);
        var undated = new FixtureToCheck(Guid.CreateVersion7(), false, _draw, null, null, null, null, venue.Id, [_swifts], []);

        Find([undated], [undated], venue: venue)
            .ShouldBe(expected is { } code ? [new(code, ConflictHandling.Warn)] : []);
    }

    [Theory]
    [InlineData("2027-02-05", true)]
    [InlineData("2027-02-06", false)]
    [InlineData("2027-11-27", false)]
    [InlineData("2027-11-28", true)]
    public void A_day_outside_the_edition_is_flagged(string day, bool flagged)
    {
        var fixture = At(0, null, _swifts) with { LocalDate = DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture) };

        Find([fixture], [fixture]).ShouldBe(flagged ? [new(FixtureConflictCode.OutsideEdition, ConflictHandling.Warn)] : []);
    }

    [Theory]
    [InlineData(89, true)]
    [InlineData(90, false)]
    [InlineData(-600, true)]
    public void A_slot_s_contest_can_t_start_before_the_one_that_fills_it_ends(int startsAfter, bool flagged)
    {
        var feeder = At(0, null, _swifts, _kestrels) with { PairingCode = "SEMI_FINALS_1" };
        var final = At(startsAfter, null) with { PairingCode = "FINAL_1", FeederCodes = ["SEMI_FINALS_1", "SEMI_FINALS_2"] };
        var ofAnotherDraw = feeder with { ContestId = Guid.CreateVersion7(), DrawId = Guid.CreateVersion7() };

        Find([final], [feeder, final, ofAnotherDraw])
            .ShouldBe(flagged ? [new(FixtureConflictCode.BeforeFeeder, ConflictHandling.Warn, feeder.ContestId)] : []);
    }

    // A published contest is checked again only when it is rescheduled, so the draft that fills its slot is flagged instead.
    [Theory]
    [InlineData(89, true, true)]
    [InlineData(90, true, false)]
    [InlineData(89, false, false)]
    public void A_draft_can_t_end_after_the_published_contest_it_fills_a_slot_of_starts(int startsAfter, bool published, bool flagged)
    {
        var feeder = At(0, null, _swifts, _kestrels) with { PairingCode = "SEMI_FINALS_1" };
        var final = At(startsAfter, null) with { PairingCode = "FINAL_1", FeederCodes = ["SEMI_FINALS_1", "SEMI_FINALS_2"], IsPublished = published };
        var ofAnotherDraw = final with { ContestId = Guid.CreateVersion7(), DrawId = Guid.CreateVersion7() };

        Find([feeder], [feeder, final, ofAnotherDraw])
            .ShouldBe(flagged ? [new(FixtureConflictCode.BeforeFeeder, ConflictHandling.Warn, final.ContestId)] : []);
    }

    private static IReadOnlyList<FixtureConflict> Find(
        FixtureToCheck[] fixtures, FixtureToCheck[] others, FixtureRules? rules = null, VenueSummary? venue = null)
    {
        var at = venue ?? _stadium;
        var found = FixtureConflicts.Find(
            fixtures, others, rules ?? FixtureRules.Default, _variant, _start, _end, new Dictionary<Guid, VenueSummary> { [at.Id] = at });
        found.Keys.ShouldBeSubsetOf(fixtures.Select(f => f.ContestId));
        return found.GetValueOrDefault(fixtures[0].ContestId, []);
    }

    private static FixtureToCheck At(int minutes, Guid? venueId, params Guid[] teams)
    {
        var startsAt = _kickOff.AddMinutes(minutes);
        return new(Guid.CreateVersion7(), false, _draw, null, startsAt, startsAt.AddMinutes(90), _start, venueId, teams, []);
    }

    private static VenueSummary Venue(VenueStatus status, string? variant) => new(
        Guid.CreateVersion7(), "Bukoto Community Stadium", null, "Africa/Kampala", "Kampala", "UG", variant is null ? [] : [variant], status,
        "bukoto-community-stadium");
}
