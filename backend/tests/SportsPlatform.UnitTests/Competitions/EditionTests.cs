using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// Editions (S09-T2b, T2c; D3–D7): a new draft with its keys, rules and first history row, the label key, the slug, the
/// dates that fit together, replacing a draft's details and rules, the lifecycle, freezing and amending the rules.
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

        edition.Update(Season2027() with { Label = "2027 season", EntryMode = EditionEntryMode.Direct }, Rules(benchMax: 5))
            .IsSuccess.ShouldBeTrue();

        (edition.Label, edition.LabelKey, edition.Slug, edition.EntryMode).ShouldBe(("2027 season", "2027 season", "2027", EditionEntryMode.Direct));
        edition.Rules.ShouldBe(Rules(benchMax: 5));
        edition.StatusHistory.ShouldHaveSingleItem();
        edition.RulesVersions.ShouldBeEmpty();
        edition.CurrentRulesVersion.ShouldBeNull();
    }

    [Theory]
    [InlineData(EditionStatus.Draft, EditionStatus.RegistrationOpen, true)]
    [InlineData(EditionStatus.RegistrationOpen, EditionStatus.RegistrationClosed, true)]
    [InlineData(EditionStatus.Draft, EditionStatus.InProgress, true)]
    [InlineData(EditionStatus.RegistrationClosed, EditionStatus.InProgress, true)]
    [InlineData(EditionStatus.Draft, EditionStatus.Cancelled, true)]
    [InlineData(EditionStatus.RegistrationOpen, EditionStatus.Cancelled, true)]
    [InlineData(EditionStatus.RegistrationClosed, EditionStatus.Cancelled, true)]
    [InlineData(EditionStatus.InProgress, EditionStatus.Cancelled, true)]
    [InlineData(EditionStatus.Draft, EditionStatus.RegistrationClosed, false)]
    [InlineData(EditionStatus.RegistrationOpen, EditionStatus.InProgress, false)]
    [InlineData(EditionStatus.RegistrationClosed, EditionStatus.RegistrationOpen, false)]
    [InlineData(EditionStatus.RegistrationOpen, EditionStatus.Draft, false)]
    [InlineData(EditionStatus.InProgress, EditionStatus.RegistrationClosed, false)]
    [InlineData(EditionStatus.Cancelled, EditionStatus.Draft, false)]
    [InlineData(EditionStatus.Cancelled, EditionStatus.Cancelled, false)]
    public void The_lifecycle_allows_only_the_moves_as_built(EditionStatus from, EditionStatus to, bool allowed) =>
        EditionTransitions.IsAllowed(from, to).ShouldBe(allowed);

    [Fact]
    public void Opening_registration_freezes_the_draft_rules_as_version_1_once()
    {
        var edition = Draft();

        edition.OpenRegistration(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        edition.CloseRegistration(SystemActor.Instance, _now.AddDays(1)).IsSuccess.ShouldBeTrue();

        edition.Status.ShouldBe(EditionStatus.RegistrationClosed);
        edition.CurrentRulesVersion.ShouldBe(1);
        var version = edition.RulesVersions.ShouldHaveSingleItem();
        (version.EditionId, version.Version, version.Reason, version.EffectiveFrom).ShouldBe((edition.Id, 1, null, _now));
        version.Rules.ShouldBe(Rules());
        edition.StatusHistory.Select(c => (c.FromStatus, c.ToStatus)).ShouldBe(
        [
            (null, EditionStatus.Draft),
            (EditionStatus.Draft, EditionStatus.RegistrationOpen),
            (EditionStatus.RegistrationOpen, EditionStatus.RegistrationClosed),
        ]);
        var frozen = edition.DomainEvents.OfType<EditionRulesVersionAdded>().ShouldHaveSingleItem();
        frozen.ShouldBe(new EditionRulesVersionAdded(edition.Id, _competitionId, 1, null, Rules().Hash, _now));
    }

    [Fact]
    public void Cancelling_a_draft_freezes_its_rules_and_keeps_the_reason()
    {
        var edition = Draft();

        edition.Cancel("  Season moved to 2028 ", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.Status.ShouldBe(EditionStatus.Cancelled);
        edition.StatusHistory[^1].Reason.ShouldBe("Season moved to 2028");
        edition.CurrentRulesVersion.ShouldBe(1);
        edition.Cancel("Again", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        edition.DomainEvents.OfType<EditionBecameCancelled>().ShouldHaveSingleItem()
            .ShouldBe(new EditionBecameCancelled(edition.Id, edition.CompetitionId, _now));
    }

    [Fact]
    public void A_direct_entry_edition_does_not_open_registration_and_a_draft_does_not_close_it()
    {
        var direct = Draft(EditionEntryMode.Direct);

        direct.OpenRegistration(SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        direct.CloseRegistration(SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        direct.Status.ShouldBe(EditionStatus.Draft);
        direct.RulesVersions.ShouldBeEmpty();
    }

    [Fact]
    public void Frozen_rules_refuse_a_change_but_the_details_still_change()
    {
        var edition = Open();

        edition.Update(Season2027(), Rules(benchMax: 5)).Error.ShouldBe(CompetitionsErrors.EditionRulesFrozen);
        edition.Update(Season2027() with { EntryMode = EditionEntryMode.Direct }, Rules()).Error
            .ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        edition.Update(Season2027() with { Label = "2027/28" }, Rules()).IsSuccess.ShouldBeTrue();

        edition.Label.ShouldBe("2027/28");
        edition.Rules.ShouldBe(Rules());
    }

    [Fact]
    public void A_cancelled_edition_takes_no_change()
    {
        var edition = Draft();
        edition.Cancel("Not held", SystemActor.Instance, _now);

        edition.Update(Season2027() with { Label = "2027 again" }, Rules()).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        edition.AmendRules(Rules(benchMax: 5), "Board", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);
        edition.Label.ShouldBe("2027");
    }

    [Fact]
    public void An_amendment_stores_the_next_version_and_keeps_the_earlier_ones()
    {
        var edition = Open();
        var later = _now.AddDays(30);

        edition.AmendRules(Rules(benchMax: 9), " Board decision, 12 January ", SystemActor.Instance, later).IsSuccess.ShouldBeTrue();

        edition.CurrentRulesVersion.ShouldBe(2);
        edition.Rules.ShouldBe(Rules(benchMax: 9));
        edition.RulesVersions.Select(v => (v.Version, v.Reason, v.Hash, v.EffectiveFrom)).ShouldBe(
        [
            (1, null, Rules().Hash, _now),
            (2, "Board decision, 12 January", Rules(benchMax: 9).Hash, later),
        ]);
        edition.DomainEvents.OfType<EditionRulesVersionAdded>().Last()
            .ShouldBe(new EditionRulesVersionAdded(edition.Id, _competitionId, 2, 1, Rules(benchMax: 9).Hash, later));
    }

    [Fact]
    public void An_amendment_needs_frozen_rules_different_rules_and_the_same_template_and_format()
    {
        Draft().AmendRules(Rules(benchMax: 5), "Board", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionStatusInvalid);

        var edition = Open();
        edition.AmendRules(Rules(), "Board", SystemActor.Instance, _now).Error.ShouldBe(CompetitionsErrors.EditionRulesUnchanged);
        Should.Throw<ArgumentException>(() =>
            edition.AmendRules(Rules(benchMax: 5) with { ParametersJson = """{"cycles":1}""" }, "Board", SystemActor.Instance, _now));
        Should.Throw<ArgumentException>(() =>
            edition.AmendRules(Rules(benchMax: 5) with { TemplateVersion = 1 }, "Board", SystemActor.Instance, _now));
        edition.CurrentRulesVersion.ShouldBe(1);
    }

    private static Edition Draft(EditionEntryMode entryMode = EditionEntryMode.Registration) =>
        Edition.Create(_competitionId, Season2027() with { EntryMode = entryMode }, Rules(), "2027", SystemActor.Instance, _now);

    private static Edition Open()
    {
        var edition = Draft();
        edition.OpenRegistration(SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        return edition;
    }
}
