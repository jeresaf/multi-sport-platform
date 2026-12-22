using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>
/// The draw (S09 D13, T5a): which order the generator gets for each seeding and an override, what a draw keeps, and the
/// edition's structure moving to <c>DRAFT</c>; publishing, reopening and starting (T5b).
/// </summary>
public sealed class DrawTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid[] _entrants = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];

    private static Dictionary<string, ParameterValue> Seeding(string? seeding)
    {
        var parameters = new Dictionary<string, ParameterValue> { [FormatParameters.Cycles] = ParameterValue.Of(2) };
        if (seeding is not null)
        {
            parameters[FormatParameters.Seeding] = ParameterValue.Of(seeding);
        }

        return parameters;
    }

    private static string? CodeOf((FormatGenerationInput? Input, FieldRefusal? Refusal) plan) => plan.Refusal?.Error.Code;

    [Fact]
    public void A_random_draw_takes_the_entrants_in_registration_order_with_a_seed_and_refuses_an_order()
    {
        var (input, refusal) = RunDrawHandler.Plan(DrawKind.Run, Seeding(Seedings.Random), _entrants, null);

        refusal.ShouldBeNull();
        input!.Entrants.ShouldBe(_entrants.Select(id => (string?)id.ToString()));
        CodeOf(RunDrawHandler.Plan(DrawKind.Run, Seeding(Seedings.Random), _entrants, [.. _entrants.Cast<Guid?>()]))
            .ShouldBe("STAGE_DRAW_ORDER_INVALID");
    }

    [Theory]
    [InlineData(Seedings.Seeded)]
    [InlineData(Seedings.Manual)]
    public void A_seeded_or_manual_draw_needs_every_entrant_once_and_keeps_the_order_given(string seeding)
    {
        Guid?[] order = [_entrants[2], _entrants[0], _entrants[1]];

        var (input, refusal) = RunDrawHandler.Plan(DrawKind.Run, Seeding(seeding), _entrants, order);

        refusal.ShouldBeNull();
        input!.Seed.ShouldBe(0UL);
        input.Entrants.ShouldBe(order.Select(id => id?.ToString()));
        CodeOf(RunDrawHandler.Plan(DrawKind.Run, Seeding(seeding), _entrants, null)).ShouldBe("STAGE_DRAW_ORDER_INVALID");
        CodeOf(RunDrawHandler.Plan(DrawKind.Run, Seeding(seeding), _entrants, [_entrants[0], _entrants[1]])).ShouldBe("STAGE_DRAW_ORDER_INVALID");
        CodeOf(RunDrawHandler.Plan(DrawKind.Run, Seeding(seeding), _entrants, [_entrants[0], _entrants[1], _entrants[1], _entrants[2]]))
            .ShouldBe("STAGE_DRAW_ORDER_INVALID");
        CodeOf(RunDrawHandler.Plan(DrawKind.Run, Seeding(seeding), _entrants, [.. order, Guid.CreateVersion7()]))
            .ShouldBe("STAGE_DRAW_ORDER_INVALID");
    }

    [Fact]
    public void A_bye_passes_to_the_generator_which_judges_it()
    {
        var (input, refusal) = RunDrawHandler.Plan(
            DrawKind.Run, Seeding(Seedings.Manual), _entrants, [_entrants[0], null, _entrants[1], _entrants[2]]);

        refusal.ShouldBeNull();
        input!.Entrants[1].ShouldBeNull();
    }

    [Fact]
    public void A_format_without_seeding_takes_an_order_or_registration_order_and_can_t_be_overridden()
    {
        RunDrawHandler.Plan(DrawKind.Run, Seeding(null), _entrants, null).Input!.Entrants
            .ShouldBe(_entrants.Select(id => (string?)id.ToString()));
        RunDrawHandler.Plan(DrawKind.Run, Seeding(null), _entrants, [_entrants[1], _entrants[0], _entrants[2]]).Input!.Entrants[0]
            .ShouldBe(_entrants[1].ToString());
        CodeOf(RunDrawHandler.Plan(DrawKind.Override, Seeding(null), _entrants, [.. _entrants.Cast<Guid?>()]))
            .ShouldBe("STAGE_DRAW_OVERRIDE_NOT_ALLOWED");
    }

    [Fact]
    public void An_override_gives_the_generator_manual_seeding_and_needs_an_order_unless_the_format_is_manual_already()
    {
        var (input, refusal) = RunDrawHandler.Plan(DrawKind.Override, Seeding(Seedings.Random), _entrants, [.. _entrants.Cast<Guid?>()]);

        refusal.ShouldBeNull();
        input!.Parameters[FormatParameters.Seeding].ShouldBe(ParameterValue.Of(Seedings.Manual));
        input.Parameters[FormatParameters.Cycles].ShouldBe(ParameterValue.Of(2));
        CodeOf(RunDrawHandler.Plan(DrawKind.Override, Seeding(Seedings.Seeded), _entrants, null)).ShouldBe("STAGE_DRAW_ORDER_INVALID");
        CodeOf(RunDrawHandler.Plan(DrawKind.Override, Seeding(Seedings.Manual), _entrants, [.. _entrants.Cast<Guid?>()]))
            .ShouldBe("STAGE_DRAW_OVERRIDE_NOT_ALLOWED");
    }

    [Fact]
    public void A_draw_keeps_its_inputs_and_rebuilds_the_generator_s_input_from_them()
    {
        var edition = NewEdition();
        var draw = NewDraw(edition.Id, DrawKind.Override, "Board decision");

        draw.Seeding.ShouldBe(Seedings.Manual);
        draw.Reason.ShouldBe("Board decision");
        draw.Entrants.ShouldBe([_entrants[0], _entrants[1]]);
        var input = draw.Input();
        input.Entrants.ShouldBe([_entrants[0].ToString(), _entrants[1].ToString()]);
        input.Parameters[FormatParameters.Seeding].ShouldBe(ParameterValue.Of(Seedings.Manual));
        input.Seed.ShouldBe(12345UL);
        draw.RulesParameters[FormatParameters.Seeding].ShouldBe(ParameterValue.Of(Seedings.Random));
        var pairing = draw.Stages.Single().Rounds.Single().Pairings.Single();
        (pairing.HomeRegistrationId, pairing.AwayRegistrationId).ShouldBe((_entrants[0], _entrants[1]));

        Should.Throw<ArgumentException>(() => NewDraw(edition.Id, DrawKind.Override, null));
        Should.Throw<ArgumentException>(() => NewDraw(edition.Id, DrawKind.Run, "Board decision"));
    }

    [Fact]
    public void A_draw_makes_the_structure_a_draft_replacing_the_last_until_published_or_cancelled()
    {
        var edition = NewEdition();
        edition.StructureStatus.ShouldBe(StructureStatus.None);
        var first = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(first, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        var second = NewDraw(edition.Id, DrawKind.Run, null);

        edition.UseDraw(second, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.StructureStatus.ShouldBe(StructureStatus.Draft);
        edition.CurrentDrawId.ShouldBe(second.Id);
        Should.Throw<ArgumentException>(() => edition.UseDraw(NewDraw(Guid.CreateVersion7(), DrawKind.Run, null), SystemActor.Instance, _now));
        edition.Cancel("Not held this year", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        edition.UseDraw(NewDraw(edition.Id, DrawKind.Run, null), SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
    }

    [Fact]
    public void Publishing_a_direct_entry_draft_freezes_its_rules_first_and_records_each_move()
    {
        var edition = NewEdition();
        var draw = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(draw, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.PublishStructure(draw, [], SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.StructureStatus.ShouldBe(StructureStatus.Published);
        edition.Status.ShouldBe(EditionStatus.Draft);
        edition.CurrentRulesVersion.ShouldBe(1);
        edition.RulesVersions.ShouldHaveSingleItem().Version.ShouldBe(1);
        edition.DomainEvents.Select(e => e.GetType()).ShouldBe([typeof(EditionRulesVersionAdded), typeof(StructurePublished)]);
        var published = edition.DomainEvents.OfType<StructurePublished>().Single();
        (published.DrawId, published.OutputHash, published.RulesVersion).ShouldBe((draw.Id, draw.OutputHash, 1));
        edition.StructureHistory.Select(c => (c.FromStatus, c.ToStatus, c.DrawId)).ShouldBe(
        [
            (StructureStatus.None, StructureStatus.Draft, draw.Id),
            (StructureStatus.Draft, StructureStatus.Published, draw.Id),
        ]);
        edition.PublishStructure(draw, [], SystemActor.Instance, _now).Error!.Code.ShouldBe("STAGE_STRUCTURE_STATUS_INVALID");
        edition.UseDraw(NewDraw(edition.Id, DrawKind.Run, null), SystemActor.Instance, _now).Error!.Code
            .ShouldBe("STAGE_STRUCTURE_STATUS_INVALID");
    }

    [Fact]
    public void A_stale_draw_isn_t_published_and_nothing_changes()
    {
        var edition = NewEdition();
        var draw = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(draw, SystemActor.Instance, _now);

        edition.PublishStructure(draw, [StaleReason.EntrantsChanged], SystemActor.Instance, _now).Error!.Code.ShouldBe("STAGE_DRAW_STALE");

        edition.StructureStatus.ShouldBe(StructureStatus.Draft);
        edition.RulesFrozen.ShouldBeFalse();
        edition.StructureHistory.Count.ShouldBe(1);
        NewEdition().PublishStructure(draw, [], SystemActor.Instance, _now).Error!.Code.ShouldBe("STAGE_STRUCTURE_STATUS_INVALID");
    }

    [Fact]
    public void Reopening_needs_a_published_structure_keeps_the_rules_frozen_and_takes_a_new_draw()
    {
        var edition = NewEdition();
        var draw = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(draw, SystemActor.Instance, _now);
        edition.ReopenStructure("Wrong venue rotation", SystemActor.Instance, _now).Error!.Code.ShouldBe("STAGE_STRUCTURE_STATUS_INVALID");
        edition.PublishStructure(draw, [], SystemActor.Instance, _now);

        edition.ReopenStructure("  Wrong venue rotation ", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.StructureStatus.ShouldBe(StructureStatus.Draft);
        edition.CurrentDrawId.ShouldBe(draw.Id);
        edition.RulesFrozen.ShouldBeTrue();
        edition.StructureHistory[^1].Reason.ShouldBe("Wrong venue rotation");
        edition.UseDraw(NewDraw(edition.Id, DrawKind.Run, null), SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        edition.Cancel("Not held this year", SystemActor.Instance, _now);
        edition.PublishStructure(NewDraw(edition.Id, DrawKind.Run, null), [], SystemActor.Instance, _now).Error!.Code
            .ShouldBe("EDITION_STATUS_INVALID");
        edition.ReopenStructure("Again", SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
    }

    [Fact]
    public void Starting_needs_two_entrants_and_a_published_structure_and_names_what_is_missing()
    {
        var edition = NewEdition();
        edition.MissingToStart(1).ShouldBe([StartRequirement.Entrants, StartRequirement.Structure]);
        edition.Start(1, SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_NOT_READY");
        var draw = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(draw, SystemActor.Instance, _now);
        edition.MissingToStart(2).ShouldBe([StartRequirement.Structure]);
        edition.PublishStructure(draw, [], SystemActor.Instance, _now);
        edition.MissingToStart(1).ShouldBe([StartRequirement.Entrants]);

        edition.Start(2, SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();

        edition.Status.ShouldBe(EditionStatus.InProgress);
        edition.RulesVersions.ShouldHaveSingleItem("publishing froze the rules: starting adds no version");
        edition.Start(2, SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
    }

    [Fact]
    public void An_edition_teams_register_for_starts_only_once_registration_is_closed()
    {
        var edition = NewEdition(EditionEntryMode.Registration);
        edition.Start(6, SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
        edition.OpenRegistration(SystemActor.Instance, _now);
        edition.Start(6, SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
        edition.CloseRegistration(SystemActor.Instance, _now);

        edition.Start(6, SystemActor.Instance, _now).Error!.Code.ShouldBe("EDITION_NOT_READY");
    }

    [Fact]
    public void A_direct_entry_draft_whose_rules_froze_at_publish_keeps_its_entry_mode()
    {
        var edition = NewEdition();
        var draw = NewDraw(edition.Id, DrawKind.Run, null);
        edition.UseDraw(draw, SystemActor.Instance, _now);
        edition.PublishStructure(draw, [], SystemActor.Instance, _now);
        var details = new EditionDetails("2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, EditionEntryMode.Registration);

        edition.Update(details, edition.Rules).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
        edition.Update(details with { EntryMode = EditionEntryMode.Direct, Label = "2027 season" }, edition.Rules).IsSuccess.ShouldBeTrue();
    }

    private static Edition NewEdition(EditionEntryMode mode = EditionEntryMode.Direct) => Edition.Create(
        Guid.CreateVersion7(),
        new EditionDetails("2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, mode),
        new EditionRules("FOOTBALL_LEAGUE", 2, "ROUND_ROBIN", 1, "{}", "{}", """{"format":{}}""", "sha256:" + new string('a', 64)),
        Edition.ProposeSlug("2027"),
        SystemActor.Instance,
        _now);

    private static Draw NewDraw(Guid editionId, DrawKind kind, string? reason)
    {
        string home = _entrants[0].ToString(), away = _entrants[1].ToString();
        var parameters = new Dictionary<string, ParameterValue> { [FormatParameters.Seeding] = ParameterValue.Of(Seedings.Manual) };
        var generated = new GeneratedFormat(
            "SINGLE_CONTEST",
            1,
            parameters,
            12345,
            [home, away],
            [new GeneratedStage("MAIN", StageType.Single, [
                new GeneratedRound(1, "ROUND_1", null, [new GeneratedPairing("ROUND_1_1", PairingSide.Entrant(home), PairingSide.Entrant(away))]),
            ])],
            "sha256:" + new string('c', 64));
        return Draw.Record(
            editionId,
            kind,
            new DrawRules("FOOTBALL_LEAGUE", 2, new Dictionary<string, ParameterValue> { [FormatParameters.Seeding] = ParameterValue.Of(Seedings.Random) }),
            generated,
            reason,
            Guid.CreateVersion7(),
            _now);
    }
}
