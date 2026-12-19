using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Changing a draft edition and reading editions (S09-T2b; D3, D5, D15, D18): the rules resolved again, the label check,
/// the version, the competition's status, IDs that belong together, the competition's list of editions and the roles.
/// </summary>
public sealed class UpdateEditionTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    // D5: the draft's request is resolved again; versions left out pin the latest ones.
    [Fact]
    public async Task A_draft_s_rules_are_resolved_again_and_its_details_replaced()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var created = Edition2027();
        created["rules"] = LeagueRules(templateVersion: 1);
        var edition = await CreateEditionAsync(owner, league, created);
        var body = Edition2027("2027 season");
        body["rules"] = LeagueRules(benchMax: 5);
        body["entryMode"] = "REGISTRATION";
        body["registrationClosesOn"] = "2027-01-31";

        using var response = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), body, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var updated = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (updated.GetProperty("label").GetString(), updated.GetProperty("slug").GetString(), updated.GetProperty("entryMode").GetString())
            .ShouldBe(("2027 season", "2027", "REGISTRATION"));
        updated.GetProperty("registrationOpensOn").ValueKind.ShouldBe(JsonValueKind.Null);
        updated.GetProperty("registrationClosesOn").GetString().ShouldBe("2027-01-31");
        var rules = updated.GetProperty("rules");
        rules.GetProperty("template").GetProperty("version").GetInt32().ShouldBe(2);
        rules.GetProperty("overrides").GetRawText().ShouldBe("""{"lineup.bench_max":5}""");
        using var preview = await owner.PostAsJsonAsync(PreviewPath("FOOTBALL_LEAGUE"), PreviewBodyOf(LeagueRules(benchMax: 5)), Ct);
        rules.GetProperty("hash").GetString().ShouldBe((await preview.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hash").GetString());
        updated.GetProperty("version").GetUInt32().ShouldNotBe(edition.GetProperty("version").GetUInt32());
        response.Headers.ETag!.Tag.ShouldBe($"\"{updated.GetProperty("version").GetUInt32()}\"");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.update");
        (entry.EntityType, entry.EntityId, entry.Outcome).ShouldBe(("Edition", IdOf(edition), AuditOutcome.Success));
    }

    [Fact]
    public async Task A_rules_problem_leaves_the_draft_as_it_was()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        var body = Edition2027();
        body["rules"] = LeagueRules(benchMax: 16);

        using var response = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), body, Ct);

        FieldsOf(await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "RULESET_PARAMETER_OUT_OF_RANGE"))
            .ShouldBe(["rules.overrides.lineup.bench_max"]);
        (await owner.ReadJsonAsync(EditionPath(league, IdOf(edition)), Ct)).GetRawText().ShouldBe(edition.GetRawText());
    }

    [Fact]
    public async Task Another_edition_s_label_is_refused_and_a_stale_version_is_a_conflict()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        var other = await CreateEditionAsync(owner, league, Edition2027("2028"));
        var stale = Edition2027("2027 season");
        stale["version"] = edition.GetProperty("version").GetUInt32();

        using var taken = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), Edition2027("2028"), Ct);
        using var sameLabel = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), Edition2027("2027"), Ct);
        using var conflict = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), stale, Ct);
        using var request = new HttpRequestMessage(HttpMethod.Put, EditionPath(league, IdOf(other)))
        {
            Content = JsonContent.Create(Edition2027("2029")),
        };
        request.Headers.IfMatch.Add(new($"\"{other.GetProperty("version").GetUInt32() + 1}\""));
        using var ifMatch = await owner.SendAsync(request, Ct);

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_LABEL_TAKEN");
        problem.GetProperty("heldBy").GetProperty("id").GetGuid().ShouldBe(IdOf(other));
        sameLabel.StatusCode.ShouldBe(HttpStatusCode.OK);
        await conflict.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");
        await ifMatch.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");
    }

    // Owner, S09-T2b plan: an archived competition's editions take no change; an inactive one's may still be prepared.
    [Theory]
    [InlineData("INACTIVE", HttpStatusCode.OK, null)]
    [InlineData("ARCHIVED", HttpStatusCode.Conflict, "COMPETITION_ARCHIVED")]
    public async Task An_archived_competition_s_edition_takes_no_change(string status, HttpStatusCode expected, string? code)
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        await MoveCompetitionAsync(owner, league, status, "No season this year");

        using var response = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), Edition2027("2027 season"), Ct);

        if (code is null)
        {
            response.StatusCode.ShouldBe(expected);
        }
        else
        {
            await response.ShouldBeProblemAsync(expected, code);
        }
    }

    // D15: the route's IDs belong together; another competition's or tenant's edition is not found.
    [Fact]
    public async Task Another_competition_s_edition_is_not_found_on_read_and_change()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (_, elsscOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var cupEdition = await CreateEditionAsync(owner, cup, Edition2027());
        var festival = await LeagueAsync(elsscOwner, "Inter-Schools Football Festival");
        var festivalEdition = await CreateEditionAsync(elsscOwner, festival, Edition2027());

        foreach (var (competitionId, editionId) in new[] { (league, IdOf(cupEdition)), (league, IdOf(festivalEdition)), (league, Guid.CreateVersion7()) })
        {
            using var read = await owner.GetAsync(EditionPath(competitionId, editionId), Ct);
            using var change = await owner.PutAsJsonAsync(EditionPath(competitionId, editionId), Edition2027(), Ct);
            await read.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
            await change.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        }
    }

    // D18: the competition lists its editions, the latest start first, with their status.
    [Fact]
    public async Task The_competition_lists_its_editions_latest_first()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var earlier = Edition2027("2026");
        earlier["startDate"] = "2026-02-07";
        earlier["endDate"] = "2026-11-28";
        var first = await CreateEditionAsync(owner, league, earlier);
        var second = await CreateEditionAsync(owner, league, Edition2027());
        await CancelEditionAsync(owner, league, IdOf(first), "Season moved to 2028");

        var competition = await owner.ReadJsonAsync(CompetitionPath(league), Ct);

        var editions = competition.GetProperty("editions").EnumerateArray().ToList();
        editions.Select(e => (IdOf(e), e.GetProperty("label").GetString(), e.GetProperty("status").GetString()))
            .ShouldBe([(IdOf(second), "2027", "DRAFT"), (IdOf(first), "2026", "CANCELLED")]);
        editions[0].EnumerateObject().Select(p => p.Name).ShouldBe(["id", "label", "slug", "startDate", "endDate", "entryMode", "status"]);
    }

    // D14: reading editions is every role that reads competitions'; changing them, those who manage competitions'.
    [Theory]
    [InlineData(IdentityRoles.TenantAdmin, true, true)]
    [InlineData(IdentityRoles.CompetitionManager, true, true)]
    [InlineData(IdentityRoles.Registrar, true, false)]
    [InlineData(IdentityRoles.ResultsOfficer, true, false)]
    [InlineData(IdentityRoles.Scorer, true, false)]
    [InlineData(IdentityRoles.DataEntry, true, false)]
    [InlineData(IdentityRoles.Viewer, true, false)]
    public async Task Roles_read_and_change_editions_as_granted(string role, bool reads, bool changes)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        var client = await MemberAsync(kmsa, "kmsa", role);

        using var read = await client.GetAsync(EditionPath(league, IdOf(edition)), Ct);
        using var change = await client.PutAsJsonAsync(EditionPath(league, IdOf(edition)), Edition2027("2027 season"), Ct);

        if (reads)
        {
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        if (changes)
        {
            change.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    // D14, D17: a competition manager assigned at one competition manages its editions and gets 403 on another's.
    [Fact]
    public async Task A_competition_manager_manages_only_their_own_competition_s_editions()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var other = await CreateEditionAsync(owner, cup, Edition2027());
        var manager = await CreateMemberAsync(
            App.Services, kmsa, "moses.okello@kmsa.example", Ct, (IdentityRoles.CompetitionManager, AssignmentScope.Competition, league));
        var client = App.ClientFor(manager.UserId, kmsa);

        var own = await CreateEditionAsync(client, league, Edition2027());
        using var read = await client.GetAsync(EditionPath(league, IdOf(own)), Ct);
        using var change = await client.PutAsJsonAsync(EditionPath(league, IdOf(own)), Edition2027("2027 season"), Ct);
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        change.StatusCode.ShouldBe(HttpStatusCode.OK, await change.Content.ReadAsStringAsync(Ct));

        using var create = await client.PostAsJsonAsync(EditionsPath(cup), Edition2027("2028"), Ct);
        using var readOther = await client.GetAsync(EditionPath(cup, IdOf(other)), Ct);
        using var changeOther = await client.PutAsJsonAsync(EditionPath(cup, IdOf(other)), Edition2027("2027 season"), Ct);
        await create.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await readOther.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await changeOther.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }

    // S09-T3a: a draft takes direct entries, so a new format must still take its entrants.
    [Fact]
    public async Task A_draft_s_new_format_must_take_the_entrants_it_has()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = IdOf(await CreateEditionAsync(owner, league, Edition2027()));
        var entrants = new List<Guid>();
        foreach (var name in new[] { "Kisaasi Kestrels FC", "Ntinda Swifts FC", "Bukoto Comets FC" })
        {
            var team = await SaveTeamAsync(App.Services, kmsa, name, Football);
            entrants.Add(IdOf(await EnterTeamAsync(owner, league, edition, team.Id)));
        }

        // SINGLE_CONTEST takes two participants.
        var body = Edition2027();
        var rules = LeagueRules();
        rules["format"] = new Dictionary<string, object?> { ["code"] = "SINGLE_CONTEST", ["parameters"] = new Dictionary<string, object?>() };
        body["rules"] = rules;
        var before = await owner.ReadJsonAsync(EditionPath(league, edition), Ct);

        using var refused = await owner.PutAsJsonAsync(EditionPath(league, edition), body, Ct);

        FieldsOf(await refused.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_ENTRANTS_FULL")).ShouldBe(["rules"]);
        (await owner.ReadJsonAsync(EditionPath(league, edition), Ct)).GetRawText().ShouldBe(before.GetRawText());

        await DecideAsync(owner, league, edition, entrants[0], "withdraw");
        using var accepted = await owner.PutAsJsonAsync(EditionPath(league, edition), body, Ct);

        accepted.StatusCode.ShouldBe(HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync(Ct));
        var updated = await accepted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        updated.GetProperty("rules").GetProperty("format").GetProperty("code").GetString().ShouldBe("SINGLE_CONTEST");
        updated.GetProperty("registrations").GetProperty("approved").GetInt32().ShouldBe(2);
    }

    // A team manager reads no edition yet: their door comes with S09-T3 (D15).
    [Fact]
    public async Task A_team_manager_neither_reads_nor_changes_editions()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        var team = await SaveTeamAsync(App.Services, kmsa, "Ntinda Swifts FC");
        var manager = await CreateMemberAsync(
            App.Services, kmsa, "joan.nansubuga@kmsa.example", Ct, (IdentityRoles.TeamManager, AssignmentScope.Team, team.Id));
        var client = App.ClientFor(manager.UserId, kmsa);

        using var read = await client.GetAsync(EditionPath(league, IdOf(edition)), Ct);
        using var change = await client.PutAsJsonAsync(EditionPath(league, IdOf(edition)), Edition2027("2027 season"), Ct);

        await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }
}
