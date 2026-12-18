using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Editions (S09-T2b; D3, D5): a new draft with its keys, rules and first history row, the label key, the slug, the
/// dates that fit together, and replacing a draft's details and rules.
/// </summary>
public sealed class EditionTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid _competitionId = Guid.CreateVersion7();

    private static EditionDetails Season2027(
        DateOnly? end = null, DateOnly? opensOn = null, DateOnly? closesOn = null) =>
        new("2027", new DateOnly(2027, 2, 6), end ?? new DateOnly(2027, 11, 27), opensOn, closesOn, EditionEntryMode.Registration);

    private static EditionRules Rules(int benchMax = 7) => new(
        "FOOTBALL_LEAGUE", 2, "ROUND_ROBIN", 1, """{"cycles":2}""", $$"""{"lineup.bench_max":{{benchMax}}}""",
        """{"format":{}}""", "sha256:" + new string((char)('0' + benchMax), 64));

    [Fact]
    public void A_new_edition_is_a_draft_with_its_keys_rules_and_the_first_row_of_its_history()
    {
        var edition = Edition.Create(_competitionId, Season2027() with { Label = "Season  2027 " }, Rules(), "season-2027", SystemActor.Instance, _now);

        (edition.CompetitionId, edition.Status, edition.Slug, edition.EntryMode)
            .ShouldBe((_competitionId, EditionStatus.Draft, "season-2027", EditionEntryMode.Registration));
        (edition.Label, edition.LabelKey).ShouldBe(("Season  2027 ", "season 2027"));
        edition.Rules.ShouldBe(Rules());
        var first = edition.StatusHistory.ShouldHaveSingleItem();
        (first.EditionId, first.FromStatus, first.ToStatus, first.Reason, first.OccurredAt)
            .ShouldBe((edition.Id, null, EditionStatus.Draft, null, _now));
    }

    [Theory]
    [InlineData("2027", "2027")]
    [InlineData("  Season\t2027 ", "season 2027")]
    [InlineData("SEASON 2027", "season 2027")]
    public void Labels_are_compared_trimmed_with_one_space_and_in_lower_case(string label, string key) =>
        Edition.LabelKeyOf(label).ShouldBe(key);

    [Fact]
    public void A_slug_is_proposed_from_the_label() =>
        (Edition.ProposeSlug("Season 2027/28"), Edition.ProposeSlug("!!!")).ShouldBe(("season-2027-28", "edition"));

    [Fact]
    public void Dates_fit_together_or_name_the_first_field_that_breaks_them()
    {
        Season2027().InvalidDateField().ShouldBeNull();
        Season2027(end: new DateOnly(2027, 2, 6), opensOn: new DateOnly(2026, 12, 1), closesOn: new DateOnly(2027, 2, 6))
            .InvalidDateField().ShouldBeNull();
        Season2027(end: new DateOnly(2027, 2, 5)).InvalidDateField().ShouldBe("endDate");
        Season2027(opensOn: new DateOnly(2027, 11, 28)).InvalidDateField().ShouldBe("registrationOpensOn");
        Season2027(closesOn: new DateOnly(2027, 11, 28)).InvalidDateField().ShouldBe("registrationClosesOn");
        Season2027(opensOn: new DateOnly(2027, 1, 15), closesOn: new DateOnly(2027, 1, 14)).InvalidDateField().ShouldBe("registrationClosesOn");
    }

    [Fact]
    public void An_edition_refuses_dates_that_do_not_fit_a_bad_slug_and_rules_without_versions()
    {
        Should.Throw<ArgumentException>(() =>
            Edition.Create(_competitionId, Season2027(end: new DateOnly(2027, 1, 1)), Rules(), "2027", SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() => Edition.Create(_competitionId, Season2027(), Rules(), "Season 2027", SystemActor.Instance, _now));
        Should.Throw<ArgumentOutOfRangeException>(() =>
            Edition.Create(_competitionId, Season2027(), Rules() with { TemplateVersion = 0 }, "2027", SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() => Edition.Create(Guid.Empty, Season2027(), Rules(), "2027", SystemActor.Instance, _now));
    }

    [Fact]
    public void A_draft_takes_new_details_and_rules_and_keeps_its_slug()
    {
        var edition = Edition.Create(_competitionId, Season2027(), Rules(), "2027", SystemActor.Instance, _now);

        edition.UpdateDraft(Season2027() with { Label = "2027 season", EntryMode = EditionEntryMode.Direct }, Rules(benchMax: 5));

        (edition.Label, edition.LabelKey, edition.Slug, edition.EntryMode).ShouldBe(("2027 season", "2027 season", "2027", EditionEntryMode.Direct));
        edition.Rules.ShouldBe(Rules(benchMax: 5));
        edition.StatusHistory.ShouldHaveSingleItem();
    }
}
