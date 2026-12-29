using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// <c>ICompetitionStructure</c> (S09 D17, T5b2), as S10 reads it: the edition, its frozen rules versions with their
/// snapshots, its approved entrants in registration order, and the structure only once published.
/// </summary>
public sealed class CompetitionStructureContractTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly string[] _teams =
    [
        "Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC", "Kansanga Harriers FC", "Nakawa Nomads FC",
        "Kireka Kingfishers FC",
    ];

    [Fact]
    public async Task A_published_double_round_robin_reads_with_its_rules_entrants_and_the_draw_s_stages_rounds_and_pairings()
    {
        var setup = await SetUpAsync(entrants: 6);
        await PostOkAsync(setup.Owner, DrawPath(setup), new { });
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        var view = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull();

        (view.EditionId, view.CompetitionId, view.Variant, view.Status).ShouldBe((setup.Edition, setup.League, Football, EditionState.Draft));
        var edition = await GetAsync(setup.Owner, EditionPath(setup.League, setup.Edition));
        (view.StartDate, view.EndDate).ShouldBe((
            DateOnly.Parse(edition.GetProperty("startDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(edition.GetProperty("endDate").GetString()!, System.Globalization.CultureInfo.InvariantCulture)));

        // Publishing froze the draft's rules as version 1: the contract gives the stored snapshot.
        var rules = view.CurrentRules.ShouldNotBeNull();
        view.RulesVersions.ShouldHaveSingleItem().ShouldBe(rules);
        rules.Version.ShouldBe(1);
        var stored = (await GetAsync(setup.Owner, EditionRulesPath(setup.League, setup.Edition))).GetProperty("versions")
            .EnumerateArray().ShouldHaveSingleItem();
        rules.Snapshot.Hash.ShouldBe(stored.GetProperty("hash").GetString());
        rules.Snapshot.Format.Code.ShouldBe("ROUND_ROBIN");

        // The entrants are the approved registrations in registration order, the order the draw was given them.
        view.Entrants.Select(e => e.RegistrationId).ShouldBe(setup.Registrations);
        view.Entrants.Select(e => e.TeamId).ShouldBe(setup.Teams);

        // The structure is the published draw's, with its rows' IDs and the same codes and sides.
        var draw = await DrawOfAsync(setup);
        var structure = view.Structure.ShouldNotBeNull();
        (structure.DrawId, structure.OutputHash).ShouldBe((draw.Id, draw.OutputHash));
        draw.Entrants.ShouldBe(setup.Registrations.Select(r => (Guid?)r));
        var stage = structure.Stages.ShouldHaveSingleItem();
        (stage.StageId, stage.Code, stage.Type).ShouldBe((draw.Stages[0].Id, draw.Stages[0].Code, StageType.League));
        stage.Rounds.Count.ShouldBe(10);
        stage.Rounds.Select(r => r.Number).ShouldBe(Enumerable.Range(1, 10));
        stage.Rounds.ShouldAllBe(r => r.Pairings.Count == 3 && r.Pairings.All(p => !p.IsBye));
        var rows = draw.Stages[0].Rounds.SelectMany(r => r.Pairings.Select(p => (Round: r, Pairing: p))).ToDictionary(x => x.Pairing.Id);
        var teamOf = setup.Registrations.Zip(setup.Teams).ToDictionary(pair => pair.First, pair => pair.Second);
        foreach (var round in stage.Rounds)
        {
            foreach (var pairing in round.Pairings)
            {
                var (rowRound, row) = rows[pairing.PairingId];
                (round.RoundId, round.Code).ShouldBe((rowRound.Id, rowRound.Code));
                pairing.Code.ShouldBe(row.Code);
                pairing.Home.ShouldBe(new PairingSideView(PairingSideKind.Entrant, row.HomeRegistrationId, null, teamOf[row.HomeRegistrationId!.Value]));
                pairing.Away.ShouldBe(new PairingSideView(PairingSideKind.Entrant, row.AwayRegistrationId, null, teamOf[row.AwayRegistrationId!.Value]));
            }
        }

        rows.Count.ShouldBe(30);

        // The event names the same draw, so a consumer can tell a replaced one.
        var published = await PublishedEventAsync(setup.Tenant);
        (published.DrawId, published.OutputHash, published.RulesVersion).ShouldBe((structure.DrawId, structure.OutputHash, rules.Version));
    }

    [Fact]
    public async Task An_amendment_adds_version_2_as_the_current_rules_and_keeps_version_1()
    {
        var setup = await SetUpAsync(entrants: 2);
        await PostOkAsync(setup.Owner, DrawPath(setup), new { });
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        await PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/start", new { });
        var before = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull().CurrentRules.ShouldNotBeNull();

        var amendedAt = TestClock.Start.AddDays(1);
        App.Clock.SetUtcNow(amendedAt);
        await AmendRulesAsync(setup.Owner, setup.League, setup.Edition, benchMax: 9, "Board decision, 12 January");

        var view = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull();
        view.Status.ShouldBe(EditionState.InProgress);
        view.RulesVersions.Select(v => v.Version).ShouldBe([1, 2]);
        (view.RulesVersions[0].Version, view.RulesVersions[0].Snapshot.CanonicalJson, view.RulesVersions[0].EffectiveFrom)
            .ShouldBe((before.Version, before.Snapshot.CanonicalJson, before.EffectiveFrom));
        var current = view.CurrentRules.ShouldNotBeNull();
        current.ShouldBe(view.RulesVersions[1]);
        current.EffectiveFrom.ShouldBe(amendedAt);
        current.Snapshot.Hash.ShouldNotBe(before.Snapshot.Hash);
        var hashes = (await GetAsync(setup.Owner, EditionRulesPath(setup.League, setup.Edition))).GetProperty("versions")
            .EnumerateArray().Select(v => v.GetProperty("hash").GetString()).ToList();
        hashes.ShouldBe([current.Snapshot.Hash, before.Snapshot.Hash]);
    }

    [Fact]
    public async Task Only_a_published_structure_is_read_and_draft_rules_have_no_version()
    {
        var setup = await SetUpAsync(entrants: 2);

        var draft = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull();
        draft.Status.ShouldBe(EditionState.Draft);
        draft.CurrentRules.ShouldBeNull();
        draft.RulesVersions.ShouldBeEmpty();
        draft.Entrants.Select(e => e.RegistrationId).ShouldBe(setup.Registrations);
        draft.Structure.ShouldBeNull();

        await PostOkAsync(setup.Owner, DrawPath(setup), new { });
        (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull().Structure.ShouldBeNull();

        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        var drawId = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull().Structure.ShouldNotBeNull().DrawId;

        // Reopened, it is a draft again: no structure, though the rules stay frozen.
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        var reopened = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull();
        reopened.Structure.ShouldBeNull();
        reopened.CurrentRules.ShouldNotBeNull().Version.ShouldBe(1);

        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull().Structure.ShouldNotBeNull().DrawId.ShouldBe(drawId);
    }

    // S10 D3: the side gives the team too, though Entrants no longer does, so fixtures can still name it.
    [Theory]
    [InlineData("withdraw")]
    [InlineData("disqualify")]
    public async Task An_entrant_removed_after_publishing_leaves_the_entrants_and_stays_in_its_pairings_with_its_team(string removal)
    {
        var setup = await SetUpAsync(entrants: 4);
        await PostOkAsync(setup.Owner, DrawPath(setup), new { });
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        var removed = setup.Registrations[1];

        await DecideAsync(setup.Owner, setup.League, setup.Edition, removed, removal, removal == "disqualify" ? "Fielded an unregistered player" : null);

        var view = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull();
        view.Entrants.Select(e => e.RegistrationId).ShouldBe(setup.Registrations.Where(r => r != removed));
        var sides = view.Structure.ShouldNotBeNull().Stages
            .SelectMany(s => s.Rounds).SelectMany(r => r.Pairings).SelectMany(p => new[] { p.Home, p.Away }).ToList();
        var its = sides.Where(side => side.RegistrationId == removed).ToList();
        its.Count.ShouldBe(6, "four entrants twice round: six meetings each");
        its.ShouldAllBe(side => side.TeamId == setup.Teams[1]);
    }

    [Fact]
    public async Task A_published_knockout_gives_byes_bracket_places_and_winner_of_sides()
    {
        var setup = await SetUpAsync(entrants: 3, knockout: true);
        var (a, b, c) = (setup.Registrations[0], setup.Registrations[1], setup.Registrations[2]);
        await PostOkAsync(setup.Owner, DrawPath(setup), new { order = new Guid?[] { a, null, b, c } });
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });

        var stage = (await ReadAsync(setup.Tenant, setup.Edition)).ShouldNotBeNull().Structure.ShouldNotBeNull().Stages.ShouldHaveSingleItem();

        stage.Type.ShouldBe(StageType.Knockout);
        var stored = (await DrawOfAsync(setup)).Stages[0].Rounds.OrderBy(r => r.Number).ToList();
        stage.Rounds.Select(r => (r.RoundId, r.Code, r.BracketPlaces)).ShouldBe(stored.Select(r => (r.Id, r.Code, r.BracketPlaces)));
        var (semiFinals, final) = (stage.Rounds[0].Pairings, stage.Rounds[1].Pairings.ShouldHaveSingleItem());
        semiFinals.Select(p => (p.Code, p.Home, p.Away, p.IsBye)).ShouldBe([
            ("SEMI_FINALS_1", Entrant(a), new PairingSideView(PairingSideKind.Bye, null, null, null), true),
            ("SEMI_FINALS_2", Entrant(b), Entrant(c), false),
        ]);
        // The bye's entrant goes straight through: the final names it, and the other semi-final's winner.
        (final.Code, final.Home, final.Away, final.IsBye).ShouldBe((
            "FINAL_1",
            Entrant(a),
            new PairingSideView(PairingSideKind.WinnerOf, null, "SEMI_FINALS_2", null),
            false));

        PairingSideView Entrant(Guid registrationId) =>
            new(PairingSideKind.Entrant, registrationId, null, setup.Teams[setup.Registrations.IndexOf(registrationId)]);
    }

    [Fact]
    public async Task An_unknown_edition_and_another_tenant_s_edition_read_as_null()
    {
        var setup = await SetUpAsync(entrants: 2);
        var (other, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        (await ReadAsync(setup.Tenant, Guid.CreateVersion7())).ShouldBeNull();
        (await ReadAsync(other, setup.Edition)).ShouldBeNull();
    }

    private static string StructurePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/structure";

    private static string DrawPath(Setup setup) => $"{StructurePath(setup)}/draw";

    private static string PublishPath(Setup setup) => $"{StructurePath(setup)}/publish";

    /// <summary>
    /// A tenant with football, a league with a direct-entry 2027 edition (a double round robin) and
    /// <paramref name="entrants"/> teams entered a second apart (a manual knockout cup with
    /// <paramref name="knockout"/>), so their registration order is the order entered.
    /// </summary>
    private async Task<Setup> SetUpAsync(int entrants, bool knockout = false)
    {
        var (tenant, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        if (knockout)
        {
            var rules = (Dictionary<string, object?>)body["rules"]!;
            rules["template"] = new Dictionary<string, object?> { ["code"] = "FOOTBALL_CUP" };
            rules["format"] = new Dictionary<string, object?>
            {
                ["code"] = "KNOCKOUT",
                ["parameters"] = new Dictionary<string, object?> { ["seeding"] = "MANUAL" },
            };
            rules["overrides"] = new Dictionary<string, object?>();
        }

        var edition = IdOf(await CreateEditionAsync(owner, league, body));
        var teams = new List<Guid>();
        var registrations = new List<Guid>();
        for (var i = 0; i < entrants; i++)
        {
            App.Clock.Advance(TimeSpan.FromSeconds(1));
            var team = (await TeamRequests.SaveTeamAsync(App.Services, tenant, _teams[i], Football)).Id;
            teams.Add(team);
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, team)));
        }

        return new(tenant, owner, league, edition, teams, registrations);
    }

    [Fact]
    public async Task Outlines_give_many_editions_as_each_reads_alone_and_leave_out_the_unknown()
    {
        var setup = await SetUpAsync(entrants: 3);
        var other = IdOf(await CreateEditionAsync(setup.Owner, setup.League, Edition2027("2028")));
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        var structures = scope.ServiceProvider.GetRequiredService<ICompetitionStructure>();

        var outlines = await structures.GetOutlinesAsync([setup.Edition, other, Guid.CreateVersion7()], Ct);

        outlines.Select(o => o.EditionId).ShouldBe([setup.Edition, other], ignoreOrder: true);
        foreach (var outline in outlines)
        {
            var alone = (await structures.GetAsync(outline.EditionId, Ct)).ShouldNotBeNull();
            outline.Status.ShouldBe(alone.Status);
            outline.Entrants.ShouldBe(alone.Entrants);
            outline.RulesVersions.Select(v => (v.Version, v.EffectiveFrom)).ShouldBe(alone.RulesVersions.Select(v => (v.Version, v.EffectiveFrom)));
        }

        outlines.Single(o => o.EditionId == setup.Edition).Entrants.Count.ShouldBe(3);
        (await structures.GetOutlinesAsync([], Ct)).ShouldBeEmpty();
        var (elssc, _) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        await using var foreign = App.Services.CreateAsyncScope();
        foreign.ServiceProvider.GetRequiredService<TenantContext>().Set(elssc);
        (await foreign.ServiceProvider.GetRequiredService<ICompetitionStructure>().GetOutlinesAsync([setup.Edition], Ct)).ShouldBeEmpty();
    }

    private async Task<EditionStructureView?> ReadAsync(Guid tenantId, Guid editionId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<ICompetitionStructure>().GetAsync(editionId, Ct);
    }

    /// <summary>The edition's current draw with its stages, rounds and pairings, as stored.</summary>
    private async Task<Draw> DrawOfAsync(Setup setup)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        return await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<Draw>().AsNoTracking().AsSplitQuery()
            .Include(d => d.Stages).ThenInclude(s => s.Rounds).ThenInclude(r => r.Pairings)
            .SingleAsync(d => d.EditionId == setup.Edition, Ct);
    }

    private async Task<StageStructurePublished.V1> PublishedEventAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var message = await scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>().Set<OutboxMessage>().AsNoTracking()
            .SingleAsync(m => m.EventName == "StageStructurePublished", Ct);
        return JsonSerializer.Deserialize<StageStructurePublished.V1>(message.Payload, MessageSerialization.Options)!;
    }

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, List<Guid> Teams, List<Guid> Registrations);
}
