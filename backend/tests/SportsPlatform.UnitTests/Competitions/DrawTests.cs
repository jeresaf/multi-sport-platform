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
/// edition's structure moving to <c>DRAFT</c>.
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
        edition.UseDraw(first).IsSuccess.ShouldBeTrue();
        var second = NewDraw(edition.Id, DrawKind.Run, null);

        edition.UseDraw(second).IsSuccess.ShouldBeTrue();

        edition.StructureStatus.ShouldBe(StructureStatus.Draft);
        edition.CurrentDrawId.ShouldBe(second.Id);
        Should.Throw<ArgumentException>(() => edition.UseDraw(NewDraw(Guid.CreateVersion7(), DrawKind.Run, null)));
        edition.Cancel("Not held this year", SystemActor.Instance, _now).IsSuccess.ShouldBeTrue();
        edition.UseDraw(NewDraw(edition.Id, DrawKind.Run, null)).Error!.Code.ShouldBe("EDITION_STATUS_INVALID");
    }

    private static Edition NewEdition() => Edition.Create(
        Guid.CreateVersion7(),
        new EditionDetails("2027", new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, EditionEntryMode.Direct),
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
