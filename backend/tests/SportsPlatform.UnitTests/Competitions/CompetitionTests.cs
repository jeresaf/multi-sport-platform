using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Competitions;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Competitions (S09-T1a; D1, D2, D20): the keys and first history row, the slug proposed from the name, the state
/// machine with its reasons, and the archived guard on details and logo.
/// </summary>
public sealed class CompetitionTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    private static CompetitionDetails MetroLeague() =>
        new("Metro Football League", "Metro League", null, "The association's senior league");

    private static Competition NewCompetition(string slug = "metro-football-league") =>
        Competition.Create("TESTBALL_FULL", MetroLeague(), slug, SystemActor.Instance, _now);

    [Fact]
    public void A_new_competition_is_active_with_its_keys_and_the_first_row_of_its_history()
    {
        var competition = NewCompetition();

        (competition.Status, competition.Variant, competition.Slug).ShouldBe((CompetitionStatus.Active, "TESTBALL_FULL", "metro-football-league"));
        (competition.Name, competition.ShortName, competition.Description).ShouldBe(("Metro Football League", "Metro League", "The association's senior league"));
        (competition.NameKey, competition.SortKey).ShouldBe(("football league metro", "metro football league"));
        competition.LogoAssetId.ShouldBeNull();
        var first = competition.StatusHistory.ShouldHaveSingleItem();
        (first.CompetitionId, first.FromStatus, first.ToStatus, first.Reason, first.OccurredAt)
            .ShouldBe((competition.Id, null, CompetitionStatus.Active, null, _now));
    }

    [Fact]
    public void A_competition_refuses_a_name_without_letters_a_bad_slug_and_a_long_variant()
    {
        Should.Throw<ArgumentException>(() => Competition.Create("TESTBALL_FULL", MetroLeague() with { Name = "--" }, "metro", SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() => NewCompetition(slug: "Metro League"));
        Should.Throw<ArgumentOutOfRangeException>(() => Competition.Create(new string('X', 51), MetroLeague(), "metro", SystemActor.Instance, _now));
    }

    [Theory]
    [InlineData("Metro Football League", "metro-football-league")]
    [InlineData("Métro Under-17 Cup!", "metro-under-17-cup")]
    [InlineData("--", "competition")]
    public void The_slug_is_proposed_from_the_name(string name, string slug) => Competition.ProposeSlug(name).ShouldBe(slug);

    [Theory]
    [InlineData(CompetitionStatus.Active, CompetitionStatus.Inactive, true)]
    [InlineData(CompetitionStatus.Active, CompetitionStatus.Archived, true)]
    [InlineData(CompetitionStatus.Inactive, CompetitionStatus.Active, true)]
    [InlineData(CompetitionStatus.Inactive, CompetitionStatus.Archived, true)]
    [InlineData(CompetitionStatus.Archived, CompetitionStatus.Inactive, true)]
    [InlineData(CompetitionStatus.Archived, CompetitionStatus.Active, false)]
    [InlineData(CompetitionStatus.Active, CompetitionStatus.Active, false)]
    [InlineData(CompetitionStatus.Inactive, CompetitionStatus.Inactive, false)]
    [InlineData(CompetitionStatus.Archived, CompetitionStatus.Archived, false)]
    public void The_state_machine_allows_only_its_moves(CompetitionStatus from, CompetitionStatus to, bool allowed) =>
        CompetitionTransitions.IsAllowed(from, to).ShouldBe(allowed);

    [Fact]
    public void A_status_change_adds_a_history_row_with_its_reason_and_a_refused_one_changes_nothing()
    {
        var competition = NewCompetition();

        competition.ChangeStatus(CompetitionStatus.Archived, "  Not run since the merger ", SystemActor.Instance, _now.AddDays(1)).IsSuccess.ShouldBeTrue();
        var refused = competition.ChangeStatus(CompetitionStatus.Active, "Back again", SystemActor.Instance, _now.AddDays(2));

        refused.Error!.Code.ShouldBe("COMPETITION_STATUS_INVALID");
        competition.Status.ShouldBe(CompetitionStatus.Archived);
        competition.StatusHistory.Select(h => (h.FromStatus, h.ToStatus, h.Reason)).ShouldBe(
            [(null, CompetitionStatus.Active, null), (CompetitionStatus.Active, CompetitionStatus.Archived, "Not run since the merger")]);
        Should.Throw<ArgumentException>(() => competition.ChangeStatus(CompetitionStatus.Inactive, " ", SystemActor.Instance, _now));
    }

    [Fact]
    public void An_archived_competition_takes_no_new_details_or_logo_but_its_logo_can_be_removed()
    {
        var competition = NewCompetition();
        var first = Guid.CreateVersion7();
        competition.SetLogo(first).Value.ShouldBeNull();
        competition.ChangeStatus(CompetitionStatus.Archived, "Not run since the merger", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        competition.Update(MetroLeague() with { Name = "Metro Premier League" }).Error!.Code.ShouldBe("COMPETITION_ARCHIVED");
        competition.SetLogo(Guid.CreateVersion7()).Error!.Code.ShouldBe("COMPETITION_ARCHIVED");
        competition.Name.ShouldBe("Metro Football League");

        competition.RemoveLogo().Value.ShouldBe(first);
        competition.RemoveLogo().Error!.Code.ShouldBe("COMPETITION_LOGO_NOT_FOUND");
    }

    [Fact]
    public void Replacing_the_logo_answers_the_one_it_replaces()
    {
        var competition = NewCompetition();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        competition.SetLogo(first).Value.ShouldBeNull();
        competition.SetLogo(second).Value.ShouldBe(first);
        competition.LogoAssetId.ShouldBe(second);
    }
}
