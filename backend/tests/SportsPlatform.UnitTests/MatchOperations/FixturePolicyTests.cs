using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>The tenant's fixture rules (S10 D11): changed whole, a change that changes nothing said so, within bounds.</summary>
public sealed class FixturePolicyTests
{
    [Fact]
    public void The_defaults_refuse_a_team_twice_and_warn_of_a_venue_within_a_quarter_of_an_hour() =>
        FixtureRules.Default.ShouldBe(new FixtureRules(ConflictHandling.Refuse, 0, ConflictHandling.Warn, 15));

    [Fact]
    public void The_rules_are_replaced_whole_and_an_unchanged_request_changes_nothing()
    {
        var policy = FixturePolicy.Create(FixtureRules.Default);
        var stricter = new FixtureRules(ConflictHandling.Warn, 2880, ConflictHandling.Refuse, 30);

        policy.Change(FixtureRules.Default with { }).ShouldBeFalse();
        policy.Change(stricter).ShouldBeTrue();

        policy.ToRules().ShouldBe(stricter);
        policy.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData(-1, 15)]
    [InlineData(10_081, 15)]
    [InlineData(0, -1)]
    [InlineData(0, 241)]
    public void Minutes_out_of_bounds_are_refused(int gap, int buffer)
    {
        var rules = FixtureRules.Default with { EntrantGapMinutes = gap, VenueBufferMinutes = buffer };

        Should.Throw<ArgumentOutOfRangeException>(() => FixturePolicy.Create(rules));
        Should.Throw<ArgumentOutOfRangeException>(() => FixturePolicy.Create(FixtureRules.Default).Change(rules));
    }
}
