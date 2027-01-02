using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The draw and the structure it makes (S09-T5a; D13, D14, D18): the format's seeding decides the order, every draw is
/// stored and re-runs to its hash (Q34), a draft structure is stale when the entrants or the format's rules change, and
/// the refusals.
/// </summary>
public sealed class StructureDrawTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly string[] _teams =
    [
        "Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC", "Kansanga Harriers FC", "Nakawa Nomads FC",
        "Kireka Kingfishers FC", "Bunga Breakers FC",
    ];

    [Fact]
    public async Task Six_entrants_in_a_double_round_robin_give_ten_rounds_of_three_pairings_and_every_draw_re_runs_to_its_hash()
    {
        var setup = await SetUpAsync(entrants: 6);

        var structure = await DrawAsync(setup.Owner, setup.League, setup.Edition, new { });

        structure.GetProperty("status").GetString().ShouldBe("DRAFT");
        structure.GetProperty("stale").GetBoolean().ShouldBeFalse();
        var draw = structure.GetProperty("draw");
        draw.GetProperty("kind").GetString().ShouldBe("RUN");
        draw.GetProperty("seeding").GetString().ShouldBe("RANDOM");
        draw.GetProperty("formatCode").GetString().ShouldBe("ROUND_ROBIN");
        draw.GetProperty("entrants").EnumerateArray().Select(e => e.GetGuid()).ShouldBe(setup.Registrations, ignoreOrder: true);
        var stage = structure.GetProperty("stages").EnumerateArray().ShouldHaveSingleItem();
        stage.GetProperty("type").GetString().ShouldBe("LEAGUE");
        var rounds = stage.GetProperty("rounds").EnumerateArray().ToList();
        rounds.Count.ShouldBe(10);
        rounds.ShouldAllBe(round => round.GetProperty("pairings").GetArrayLength() == 3);
        var meetings = rounds
            .SelectMany(round => round.GetProperty("pairings").EnumerateArray())
            .Select(p => (Home: EntrantOf(p, "home"), Away: EntrantOf(p, "away")))
            .ToList();
        foreach (var a in setup.Registrations)
        {
            foreach (var b in setup.Registrations.Where(b => b != a))
            {
                meetings.Count(m => m.Home == a && m.Away == b).ShouldBe(1, "a double round robin meets home and away once each");
            }
        }

        var named = rounds[0].GetProperty("pairings")[0].GetProperty("home").GetProperty("entrant").GetProperty("team").GetProperty("name").GetString();
        _teams.ShouldContain(named);

        // Another draw replaces the structure; both stay, and each re-runs to its stored hash (Q34).
        var again = await DrawAsync(setup.Owner, setup.League, setup.Edition, new { });
        again.GetProperty("draw").GetProperty("id").GetGuid().ShouldNotBe(draw.GetProperty("id").GetGuid());
        await ShouldReproduceEveryDrawAsync(setup.Tenant, expected: 2);
        var history = await GetAsync(setup.Owner, DrawsPath(setup.League, setup.Edition));
        history.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("current").GetBoolean()).ShouldBe([true, false]);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var audit = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "stage.draw.run").ToList();
        audit.Count.ShouldBe(2);
        audit.ShouldAllBe(entry => entry.EntityId == setup.Edition);
    }

    [Fact]
    public async Task A_random_draw_takes_no_order_and_a_seeded_draw_needs_each_entrant_once()
    {
        var random = await SetUpAsync(entrants: 3);
        await ShouldRefuseAsync(
            random.Owner, DrawPath(random.League, random.Edition), new { order = random.Registrations }, HttpStatusCode.UnprocessableEntity,
            "STAGE_DRAW_ORDER_INVALID", "order");

        var seeded = await SetUpAsync(entrants: 4, seeding: "SEEDED", slug: "elssc");
        var path = DrawPath(seeded.League, seeded.Edition);
        await ShouldRefuseAsync(seeded.Owner, path, new { }, HttpStatusCode.UnprocessableEntity, "STAGE_DRAW_ORDER_INVALID", "order");
        await ShouldRefuseAsync(
            seeded.Owner, path, new { order = seeded.Registrations.Take(3) }, HttpStatusCode.UnprocessableEntity, "STAGE_DRAW_ORDER_INVALID", "order");
        await ShouldRefuseAsync(
            seeded.Owner, path, new { order = seeded.Registrations.Append(seeded.Registrations[0]) }, HttpStatusCode.UnprocessableEntity,
            "STAGE_DRAW_ORDER_INVALID", "order");
        await ShouldRefuseAsync(
            seeded.Owner, path, new { order = seeded.Registrations.Take(3).Append(Guid.CreateVersion7()) }, HttpStatusCode.UnprocessableEntity,
            "STAGE_DRAW_ORDER_INVALID", "order");

        var order = seeded.Registrations.AsEnumerable().Reverse().ToList();
        var draw = (await DrawAsync(seeded.Owner, seeded.League, seeded.Edition, new { order })).GetProperty("draw");

        draw.GetProperty("seeding").GetString().ShouldBe("SEEDED");
        draw.GetProperty("seed").GetString().ShouldBe("0");
        draw.GetProperty("entrants").EnumerateArray().Select(e => e.GetGuid()).ShouldBe(order);
        await ShouldReproduceEveryDrawAsync(seeded.Tenant, expected: 1);
    }

    [Fact]
    public async Task An_override_draws_a_manual_order_with_a_reason_and_is_refused_when_the_format_already_takes_one()
    {
        var setup = await SetUpAsync(entrants: 4);
        var path = OverridePath(setup.League, setup.Edition);
        var order = setup.Registrations.AsEnumerable().Reverse().ToList();
        await ShouldRefuseAsync(setup.Owner, path, new { order }, HttpStatusCode.BadRequest, "VALIDATION_REASON_REQUIRED", "reason");
        await ShouldRefuseAsync(
            setup.Owner, path, new { reason = "Board decision" }, HttpStatusCode.UnprocessableEntity, "STAGE_DRAW_ORDER_INVALID", "order");

        using var response = await setup.Owner.PostAsJsonAsync(path, new { order, reason = "Board decision, 12 January" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var draw = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("draw");
        draw.GetProperty("kind").GetString().ShouldBe("OVERRIDE");
        draw.GetProperty("seeding").GetString().ShouldBe("MANUAL");
        draw.GetProperty("reason").GetString().ShouldBe("Board decision, 12 January");
        draw.GetProperty("parameters").GetProperty("seeding").GetString().ShouldBe("MANUAL");
        draw.GetProperty("entrants").EnumerateArray().Select(e => e.GetGuid()).ShouldBe(order);
        await ShouldReproduceEveryDrawAsync(setup.Tenant, expected: 1);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Where(e => e.ActionCode == "stage.draw.override" && e.Outcome == AuditOutcome.Success)
            .ShouldHaveSingleItem().Reason.ShouldBe("Board decision, 12 January");

        var manual = await SetUpAsync(entrants: 4, seeding: "MANUAL", slug: "elssc");
        await ShouldRefuseAsync(
            manual.Owner, OverridePath(manual.League, manual.Edition), new { order = manual.Registrations, reason = "Board decision" },
            HttpStatusCode.UnprocessableEntity, "STAGE_DRAW_OVERRIDE_NOT_ALLOWED", null);
    }

    [Fact]
    public async Task A_manual_knockout_takes_its_bracket_lines_with_byes_and_one_entrant_is_too_few()
    {
        var setup = await SetUpAsync(entrants: 3, knockout: true);
        var (a, b, c) = (setup.Registrations[0], setup.Registrations[1], setup.Registrations[2]);
        await ShouldRefuseAsync(
            setup.Owner, DrawPath(setup.League, setup.Edition), new { order = new Guid?[] { a, null, null, b, c } },
            HttpStatusCode.UnprocessableEntity, "FORMAT_ENTRANTS_INVALID", "order");

        var structure = await DrawAsync(setup.Owner, setup.League, setup.Edition, new { order = new Guid?[] { a, null, b, c } });

        var rounds = structure.GetProperty("stages")[0].GetProperty("rounds").EnumerateArray().ToList();
        rounds.Select(r => r.GetProperty("code").GetString()).ShouldBe(["SEMI_FINALS", "FINAL"]);
        var bye = rounds[0].GetProperty("pairings")[0];
        bye.GetProperty("bye").GetBoolean().ShouldBeTrue();
        bye.GetProperty("away").GetProperty("kind").GetString().ShouldBe("BYE");
        var final = rounds[1].GetProperty("pairings")[0];
        final.GetProperty("away").GetProperty("kind").GetString().ShouldBe("WINNER_OF");
        final.GetProperty("away").GetProperty("pairing").GetString().ShouldBe("SEMI_FINALS_2");
        await ShouldReproduceEveryDrawAsync(setup.Tenant, expected: 1);

        var alone = await SetUpAsync(entrants: 1, slug: "elssc");
        await ShouldRefuseAsync(
            alone.Owner, DrawPath(alone.League, alone.Edition), new { }, HttpStatusCode.UnprocessableEntity,
            "FORMAT_PARTICIPANT_COUNT_INVALID", "entrants");
    }

    [Fact]
    public async Task A_draft_structure_is_stale_once_the_entrants_or_the_format_s_rules_change_and_not_for_another_override()
    {
        var setup = await SetUpAsync(entrants: 4, spareTeam: true);
        await DrawAsync(setup.Owner, setup.League, setup.Edition, new { });

        // A bench size changed in the draft rules doesn't touch the structure.
        await UpdateRulesAsync(setup, cycles: 2, benchMax: 9);
        (await StructureAsync(setup)).GetProperty("stale").GetBoolean().ShouldBeFalse();

        await UpdateRulesAsync(setup, cycles: 1, benchMax: 9);
        var changedRules = await StructureAsync(setup);
        changedRules.GetProperty("stale").GetBoolean().ShouldBeTrue();
        changedRules.GetProperty("staleReasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["RULES_CHANGED"]);
        await UpdateRulesAsync(setup, cycles: 2, benchMax: 9);
        (await StructureAsync(setup)).GetProperty("stale").GetBoolean().ShouldBeFalse();

        var entered = IdOf(await EnterTeamAsync(setup.Owner, setup.League, setup.Edition, setup.SpareTeam!.Value));
        (await StructureAsync(setup)).GetProperty("staleReasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["ENTRANTS_CHANGED"]);
        var edition = await GetAsync(setup.Owner, EditionPath(setup.League, setup.Edition));
        edition.GetProperty("structure").GetProperty("status").GetString().ShouldBe("DRAFT");
        edition.GetProperty("structure").GetProperty("stale").GetBoolean().ShouldBeTrue();

        // Withdrawing the new entrant brings the drawn ones back; withdrawing a drawn one makes it stale again.
        await DecideAsync(setup.Owner, setup.League, setup.Edition, entered, "withdraw");
        (await StructureAsync(setup)).GetProperty("stale").GetBoolean().ShouldBeFalse();
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[0], "withdraw");
        (await StructureAsync(setup)).GetProperty("staleReasons").EnumerateArray().Select(r => r.GetString()).ShouldBe(["ENTRANTS_CHANGED"]);

        // Drawing again matches the edition once more.
        (await DrawAsync(setup.Owner, setup.League, setup.Edition, new { })).GetProperty("stale").GetBoolean().ShouldBeFalse();
    }

    // The rules are frozen when registration opens, so they can't be changed once a team withdraws.
    [Fact]
    public async Task A_cup_with_a_third_place_contest_is_still_drawn_when_three_teams_are_left()
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var rules = (Dictionary<string, object?>)body["rules"]!;
        rules["template"] = new { code = "FOOTBALL_CUP" };
        rules["format"] = new { code = "KNOCKOUT", parameters = new { seeding = "RANDOM", third_place_contest = true } };
        rules["overrides"] = new Dictionary<string, object?>();
        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var registrations = new List<Guid>();
        foreach (var name in _teams.Take(4))
        {
            var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football)).Id;
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, team)));
        }

        RoundCodesOf(await DrawAsync(owner, league, edition, new { })).ShouldBe(["SEMI_FINALS", "THIRD_PLACE", "FINAL"]);

        await DecideAsync(owner, league, edition, registrations[3], "withdraw");
        RoundCodesOf(await DrawAsync(owner, league, edition, new { })).ShouldBe(["SEMI_FINALS", "FINAL"]);

        static IEnumerable<string?> RoundCodesOf(JsonElement structure) => structure.GetProperty("stages").EnumerateArray()
            .SelectMany(s => s.GetProperty("rounds").EnumerateArray()).Select(r => r.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_draw_is_refused_on_a_published_structure_a_cancelled_edition_another_competition_s_edition_and_an_archived_competition()
    {
        var setup = await SetUpAsync(entrants: 2);
        var path = DrawPath(setup.League, setup.Edition);
        (await GetAsync(setup.Owner, StructurePath(setup.League, setup.Edition))).GetProperty("status").GetString().ShouldBe("NONE");
        await DrawAsync(setup.Owner, setup.League, setup.Edition, new { });

        using (var publish = await setup.Owner.PostAsJsonAsync($"{StructurePath(setup.League, setup.Edition)}/publish", new { }, Ct))
        {
            publish.StatusCode.ShouldBe(HttpStatusCode.OK, await publish.Content.ReadAsStringAsync(Ct));
        }

        await ShouldRefuseAsync(setup.Owner, path, new { }, HttpStatusCode.Conflict, "STAGE_STRUCTURE_STATUS_INVALID", null);
        using (var reopen = await setup.Owner.PostAsJsonAsync(
            $"{StructurePath(setup.League, setup.Edition)}/reopen", new { reason = "Draw again" }, Ct))
        {
            reopen.StatusCode.ShouldBe(HttpStatusCode.OK, await reopen.Content.ReadAsStringAsync(Ct));
        }

        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        await ShouldRefuseAsync(setup.Owner, DrawPath(other, setup.Edition), new { }, HttpStatusCode.NotFound, "EDITION_NOT_FOUND", null);
        using (var read = await setup.Owner.GetAsync(StructurePath(other, setup.Edition), Ct))
        {
            read.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await ShouldRefuseAsync(setup.Owner, path, new { }, HttpStatusCode.Conflict, "COMPETITION_ARCHIVED", null);
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");

        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await ShouldRefuseAsync(setup.Owner, path, new { }, HttpStatusCode.Conflict, "EDITION_STATUS_INVALID", null);
    }

    [Fact]
    public async Task A_competition_manager_draws_on_their_competition_alone_and_a_team_manager_reads_no_structure()
    {
        var setup = await SetUpAsync(entrants: 2);
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        var own = await CreateMemberAsync(
            App.Services, setup.Tenant, "moses.okello@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League));
        var elsewhere = await CreateMemberAsync(
            App.Services, setup.Tenant, "grace.atim@kmsa.example", Ct,
            (IdentityRoles.CompetitionManager, AssignmentScope.Competition, other));
        var team = (await TeamRequests.SaveTeamAsync(App.Services, setup.Tenant, "Bweyogerere Hornets FC", Football)).Id;
        var teamManager = await CreateMemberAsync(
            App.Services, setup.Tenant, "joan.nansubuga@kmsa.example", Ct, AtTeam(IdentityRoles.TeamManager, team));
        using var manager = App.ClientFor(own.UserId, setup.Tenant);
        using var stranger = App.ClientFor(elsewhere.UserId, setup.Tenant);
        using var teamClient = App.ClientFor(teamManager.UserId, setup.Tenant);

        (await DrawAsync(manager, setup.League, setup.Edition, new { })).GetProperty("status").GetString().ShouldBe("DRAFT");
        (await GetAsync(manager, DrawsPath(setup.League, setup.Edition))).GetProperty("items").GetArrayLength().ShouldBe(1);

        using (var read = await stranger.GetAsync(StructurePath(setup.League, setup.Edition), Ct))
        {
            await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        await ShouldRefuseAsync(stranger, DrawPath(setup.League, setup.Edition), new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN", null);
        using (var draws = await teamClient.GetAsync(DrawsPath(setup.League, setup.Edition), Ct))
        {
            await draws.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_viewer_reads_the_structure_and_draws_and_can_t_run_the_draw()
    {
        var setup = await SetUpAsync(entrants: 2);
        await DrawAsync(setup.Owner, setup.League, setup.Edition, new { });
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        (await GetAsync(viewer, StructurePath(setup.League, setup.Edition))).GetProperty("status").GetString().ShouldBe("DRAFT");
        (await GetAsync(viewer, DrawsPath(setup.League, setup.Edition))).GetProperty("items").GetArrayLength().ShouldBe(1);
        await ShouldRefuseAsync(viewer, DrawPath(setup.League, setup.Edition), new { }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN", null);
        await ShouldRefuseAsync(
            viewer, OverridePath(setup.League, setup.Edition), new { order = setup.Registrations, reason = "Board decision" },
            HttpStatusCode.Forbidden, "AUTH_FORBIDDEN", null);
    }

    private static string StructurePath(Guid league, Guid edition) => $"{EditionPath(league, edition)}/structure";

    private static string DrawPath(Guid league, Guid edition) => $"{StructurePath(league, edition)}/draw";

    private static string OverridePath(Guid league, Guid edition) => $"{DrawPath(league, edition)}/override";

    private static string DrawsPath(Guid league, Guid edition) => $"{EditionPath(league, edition)}/draws";

    private static Guid? EntrantOf(JsonElement pairing, string side) =>
        pairing.GetProperty(side).GetProperty("entrant") is { ValueKind: JsonValueKind.Object } entrant
            ? entrant.GetProperty("registrationId").GetGuid()
            : null;

    /// <summary>
    /// A tenant with football, a league whose edition (direct entry) uses <paramref name="seeding"/> (the format's default,
    /// RANDOM, when null) in a double round robin, or a manual knockout cup, with <paramref name="entrants"/> teams entered
    /// in order; with <paramref name="spareTeam"/>, one more team that isn't entered.
    /// </summary>
    private async Task<Setup> SetUpAsync(
        int entrants, string? seeding = null, bool knockout = false, bool spareTeam = false, string slug = "kmsa")
    {
        var (tenant, owner) = await FootballTenantAsync(slug, IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var rules = (Dictionary<string, object?>)body["rules"]!;
        if (knockout)
        {
            rules["template"] = new Dictionary<string, object?> { ["code"] = "FOOTBALL_CUP" };
            rules["format"] = new Dictionary<string, object?>
            {
                ["code"] = "KNOCKOUT",
                ["parameters"] = new Dictionary<string, object?> { ["seeding"] = "MANUAL" },
            };
            rules["overrides"] = new Dictionary<string, object?>();
        }
        else if (seeding is not null)
        {
            var format = (Dictionary<string, object?>)rules["format"]!;
            ((Dictionary<string, object?>)format["parameters"]!)["seeding"] = seeding;
        }

        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var registrations = new List<Guid>();
        for (var i = 0; i < entrants; i++)
        {
            var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, _teams[i], Football)).Id;
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, team)));
        }

        Guid? spare = spareTeam ? (await TeamRequests.SaveTeamAsync(App.Services, tenant, _teams[^1], Football)).Id : null;
        return new(tenant, owner, league, edition, registrations, spare, body);
    }

    private static async Task UpdateRulesAsync(Setup setup, int cycles, int benchMax)
    {
        var rules = (Dictionary<string, object?>)setup.EditionBody["rules"]!;
        var format = (Dictionary<string, object?>)rules["format"]!;
        ((Dictionary<string, object?>)format["parameters"]!)["cycles"] = cycles;
        ((Dictionary<string, object?>)rules["overrides"]!)["lineup.bench_max"] = benchMax;
        using var response = await setup.Owner.PutAsJsonAsync(EditionPath(setup.League, setup.Edition), setup.EditionBody, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private static Task<JsonElement> StructureAsync(Setup setup) => GetAsync(setup.Owner, StructurePath(setup.League, setup.Edition));

    private static async Task<JsonElement> DrawAsync(HttpClient client, Guid league, Guid edition, object body)
    {
        using var response = await client.PostAsJsonAsync(DrawPath(league, edition), body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task ShouldRefuseAsync(HttpClient client, string path, object body, HttpStatusCode status, string code, string? field)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        var problem = JsonSerializer.Deserialize<JsonElement>(text);
        problem.GetProperty("code").GetString().ShouldBe(code);
        if (field is not null)
        {
            FieldsOf(problem).ShouldContain(field);
        }
    }

    /// <summary>Re-runs every stored draw of the tenant from its inputs and seed and compares its hash (Q34).</summary>
    private async Task ShouldReproduceEveryDrawAsync(Guid tenant, int expected)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var formats = scope.ServiceProvider.GetRequiredService<IFormatDefinitions>();
        var generators = scope.ServiceProvider.GetRequiredService<IFormatGenerators>();
        var draws = await context.Set<Draw>().AsNoTracking().ToListAsync(Ct);
        draws.Count.ShouldBe(expected);
        foreach (var draw in draws)
        {
            var format = (await formats.GetAsync(draw.FormatCode, draw.FormatVersion, Ct)).ShouldNotBeNull();
            var again = generators.Generate(format, draw.Input());
            again.IsSuccess.ShouldBeTrue();
            again.Value.OutputHash.ShouldBe(draw.OutputHash);
        }
    }

    private sealed record Setup(
        Guid Tenant, HttpClient Owner, Guid League, Guid Edition, List<Guid> Registrations, Guid? SpareTeam,
        Dictionary<string, object?> EditionBody);
}
