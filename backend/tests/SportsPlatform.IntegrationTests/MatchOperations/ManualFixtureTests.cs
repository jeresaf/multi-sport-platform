using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// <c>fixture.create</c> and <c>fixture.discard</c> (S10 D7, D17, D18): an extra draft in a league round, its refusals, what
/// may be deleted, and who may do either.
/// </summary>
public sealed class ManualFixtureTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly string[] _bodyFields = ["roundId", "homeRegistrationId", "awayRegistrationId"];

    // Five entrants: a round has two pairings and a bye, so an extra fixture is its fourth.
    [Fact]
    public async Task An_extra_fixture_is_an_undated_manual_draft_last_in_its_round()
    {
        var setup = await SetUpAsync(entrants: 5);
        await PublishAsync(setup);
        var structure = await StructureAsync(setup);
        var round = structure.Stages[0].Rounds[1];

        // Before generating too: the pairings keep their places.
        using var response = await PostAsync(setup, Body(setup, round.RoundId, 2, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.Location.ShouldNotBeNull().ToString().ShouldBe($"{FixturesPath(setup)}/{Id(created)}");
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{created.GetProperty("version").GetUInt32()}\"");
        (await ReadAsync(setup, $"/{Id(created)}")).GetRawText().ShouldBe(created.GetRawText());
        (Text(created, "source"), Text(created, "publication"), Text(created, "status"), Text(created, "pairingCode")).ShouldBe(("MANUAL", "DRAFT", "NOT_STARTED", null));
        created.GetProperty("pairingId").ValueKind.ShouldBe(JsonValueKind.Null);
        (Id(created.GetProperty("round")), created.GetProperty("sequence").GetInt32(), created.GetProperty("schedule").ValueKind)
            .ShouldBe((round.RoundId, 4, JsonValueKind.Null));
        (created.GetProperty("home").GetProperty("registrationId").GetGuid(), created.GetProperty("away").GetProperty("registrationId").GetGuid())
            .ShouldBe((setup.Registrations[2], setup.Registrations[0]));

        // Generating keeps it, and the same two can meet once more.
        (await GenerateAsync(setup)).GetProperty("created").GetInt32().ShouldBe(20);
        (await CreateAsync(setup, round.RoundId, 2, 0)).GetProperty("sequence").GetInt32().ShouldBe(5);
        Items(await ReadAsync(setup, $"?roundId={round.RoundId}")).Select(f => Text(f, "source"))
            .ShouldBe(["GENERATED", "GENERATED", "MANUAL", "MANUAL"]);
        Items(await ReadAsync(setup, "/rounds"))[1].GetProperty("drafts").GetInt32().ShouldBe(4);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "fixture.create" && e.EntityId == Id(created));
        (entry.EntityType, entry.Outcome).ShouldBe(("Contest", AuditOutcome.Success));
        JsonDocument.Parse(entry.Metadata!).RootElement.GetProperty("roundId").GetGuid().ShouldBe(round.RoundId);
    }

    [Fact]
    public async Task Rounds_and_entrants_that_can_t_take_an_extra_fixture_are_refused_with_the_field()
    {
        var setup = await SetUpAsync(entrants: 4);
        await RefusedAsync(setup, Body(setup, Guid.CreateVersion7(), 0, 1), HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        await PublishAsync(setup);
        var round = (await StructureAsync(setup)).Stages[0].Rounds[0].RoundId;
        await DecideAsync(setup.Owner, setup.League, setup.Edition, setup.Registrations[3], "disqualify", "Fielded an unregistered player");

        await RefusedAsync(setup, Body(setup, Guid.CreateVersion7(), 0, 1), HttpStatusCode.UnprocessableEntity, "FIXTURE_ROUND_NOT_FOUND", "roundId");
        await RefusedAsync(setup, Body(setup, round, 1, 1), HttpStatusCode.UnprocessableEntity, "FIXTURE_ENTRANT_INVALID", "awayRegistrationId");
        await RefusedAsync(setup, Body(setup, round, 3, 1), HttpStatusCode.UnprocessableEntity, "FIXTURE_ENTRANT_INVALID", "homeRegistrationId");
        await RefusedAsync(setup, Body(setup, round, 0, 3), HttpStatusCode.UnprocessableEntity, "FIXTURE_ENTRANT_INVALID", "awayRegistrationId");
        await RefusedAsync(setup, new { }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", _bodyFields);

        // A pairing is sent alone.
        await RefusedAsync(setup, new { pairingId = Guid.CreateVersion7(), roundId = round }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", "pairingId");
        await RefusedAsync(setup, new { pairingId = Guid.Empty }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST", "pairingId");

        (await ContestsAsync(setup.Tenant)).ShouldBeEmpty();
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Count(e => e.ActionCode == "fixture.create" && e.Outcome != AuditOutcome.Success && e.EntityId == setup.Edition)
            .ShouldBe(5, "every refusal but the malformed body's");
    }

    [Fact]
    public async Task A_bracket_takes_no_extra_fixture()
    {
        var setup = await SetUpAsync(entrants: 2, knockout: true);
        await PublishAsync(setup, new { order = new Guid?[] { setup.Registrations[0], setup.Registrations[1] } });

        await RefusedAsync(
            setup, Body(setup, (await StructureAsync(setup)).Stages[0].Rounds[0].RoundId, 0, 1),
            HttpStatusCode.UnprocessableEntity, "FIXTURE_STAGE_INVALID", "roundId");
    }

    [Fact]
    public async Task Only_a_manual_draft_is_deleted()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var generated = (await ContestsAsync(setup.Tenant))[0];
        var extra = await CreateAsync(setup, generated.RoundId, 0, 1);
        var published = Id(await CreateAsync(setup, generated.RoundId, 1, 0));
        await PublishContestAsync(setup, published, "NOT_STARTED");

        await DiscardRefusedAsync(setup, generated.Id, HttpStatusCode.Conflict, "FIXTURE_NOT_MANUAL");
        await DiscardRefusedAsync(setup, published, HttpStatusCode.Conflict, "FIXTURE_PUBLICATION_INVALID");
        await DiscardRefusedAsync(setup, Guid.CreateVersion7(), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");

        // Dated since it was read: the version is stale.
        var dated = await ScheduleAsync(setup, Id(extra), "2027-02-06", "14:00");
        await DiscardRefusedAsync(setup, Id(extra), HttpStatusCode.Conflict, "CONTEST_CONCURRENCY_CONFLICT", extra.GetProperty("version").GetUInt32());
        using (var discarded = await DeleteAsync(setup, Id(extra), dated.GetProperty("version").GetUInt32()))
        {
            discarded.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await DiscardRefusedAsync(setup, Id(extra), HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        (await ContestsAsync(setup.Tenant)).Select(c => c.Id).ShouldNotContain(Id(extra));
        (await ContestsAsync(setup.Tenant)).Count.ShouldBe(3);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "fixture.discard" && e.Outcome == AuditOutcome.Success);
        (entry.EntityType, entry.EntityId).ShouldBe(("Contest", Id(extra)));
        JsonDocument.Parse(entry.Metadata!).RootElement.GetProperty("homeRegistrationId").GetGuid().ShouldBe(setup.Registrations[0]);
    }

    // An earlier draw's manual draft can go too; an archived competition's and a cancelled edition's fixtures can't change.
    [Fact]
    public async Task A_reopened_structure_s_draft_is_deleted_and_an_archived_competition_and_a_cancelled_edition_take_no_change()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var round = (await ContestsAsync(setup.Tenant))[0].RoundId;
        var first = Id(await CreateAsync(setup, round, 0, 1));
        var second = Id(await CreateAsync(setup, round, 0, 1));
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/reopen", new { reason = "Board decision" });
        await RefusedAsync(setup, Body(setup, round, 0, 1), HttpStatusCode.Conflict, "FIXTURE_STRUCTURE_NOT_PUBLISHED");
        using (var discarded = await DeleteAsync(setup, first))
        {
            discarded.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await MoveCompetitionAsync(setup.Owner, setup.League, "ARCHIVED", "Merged into the new league");
        await RefusedAsync(setup, Body(setup, round, 0, 1), HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await DiscardRefusedAsync(setup, second, HttpStatusCode.Conflict, "FIXTURE_COMPETITION_ARCHIVED");
        await MoveCompetitionAsync(setup.Owner, setup.League, "INACTIVE", "Merger called off");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        await RefusedAsync(setup, Body(setup, round, 0, 1), HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
        await DiscardRefusedAsync(setup, second, HttpStatusCode.Conflict, "FIXTURE_EDITION_STATUS_INVALID");
    }

    // D17: each waits for the one before, so no two take the same place.
    [Fact]
    public async Task Extra_fixtures_added_at_once_take_places_in_turn()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var round = (await ContestsAsync(setup.Tenant))[0].RoundId;

        var created = await Task.WhenAll(CreateAsync(setup, round, 0, 1), CreateAsync(setup, round, 1, 0), CreateAsync(setup, round, 0, 1));

        created.Select(f => f.GetProperty("sequence").GetInt32()).Order().ShouldBe([2, 3, 4]);
    }

    [Fact]
    public async Task IDs_that_don_t_belong_together_and_another_tenant_s_are_not_found()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var generated = (await ContestsAsync(setup.Tenant))[0];
        var extra = Id(await CreateAsync(setup, generated.RoundId, 0, 1));
        var otherLeague = await LeagueAsync(setup.Owner, "Metro Women's League");
        var otherEdition = IdOf(await CreateEditionAsync(setup.Owner, otherLeague, Edition2027()));
        var (_, stranger) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);

        foreach (var wrong in new[] { setup with { League = otherLeague }, setup with { Edition = Guid.CreateVersion7() }, setup with { Owner = stranger } })
        {
            await RefusedAsync(wrong, Body(setup, generated.RoundId, 0, 1), HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
            await DiscardRefusedAsync(wrong, extra, HttpStatusCode.NotFound, "FIXTURE_EDITION_NOT_FOUND");
        }

        await DiscardRefusedAsync(setup with { League = otherLeague, Edition = otherEdition }, extra, HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        (await ContestsAsync(setup.Tenant)).Count(c => c.Source == ContestSource.Manual).ShouldBe(1);
    }

    [Fact]
    public async Task A_competition_manager_adds_and_deletes_in_their_competition_alone_and_readers_don_t()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var round = (await ContestsAsync(setup.Tenant))[0].RoundId;
        var other = await LeagueAsync(setup.Owner, "Metro Women's League");
        using var manager = await ScopedAsync("moses.okello@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, setup.League);
        using var elsewhere = await ScopedAsync("grace.atim@kmsa.example", IdentityRoles.CompetitionManager, AssignmentScope.Competition, other);
        using var teamManager = await ScopedAsync("joan.nakato@kmsa.example", IdentityRoles.TeamManager, AssignmentScope.Team, setup.Teams[0]);
        var viewer = await MemberAsync(setup.Tenant, "kmsa", IdentityRoles.Viewer);

        var extra = Id(await CreateAsync(setup with { Owner = manager }, round, 0, 1));
        foreach (var denied in new[] { elsewhere, teamManager, viewer })
        {
            await RefusedAsync(setup with { Owner = denied }, Body(setup, round, 0, 1), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await DiscardRefusedAsync(setup with { Owner = denied }, extra, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }

        using var discarded = await DeleteAsync(setup with { Owner = manager }, extra);
        discarded.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        async Task<HttpClient> ScopedAsync(string email, string role, AssignmentScope scope, Guid id) =>
            App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, email, Ct, (role, scope, id))).UserId, setup.Tenant);
    }

    private static object Body(Setup setup, Guid roundId, int home, int away) =>
        new { roundId, homeRegistrationId = setup.Registrations[home], awayRegistrationId = setup.Registrations[away] };

    private static Task<HttpResponseMessage> PostAsync(Setup setup, object body) => setup.Owner.PostAsJsonAsync(FixturesPath(setup), body, Ct);

    private static async Task RefusedAsync(Setup setup, object body, HttpStatusCode status, string code, params string[] fields)
    {
        using var response = await PostAsync(setup, body);
        var problem = await response.ShouldBeProblemAsync(status, code);
        if (fields.Length > 0)
        {
            Items(problem, "errors").Select(e => Text(e, "field")).ShouldBe(fields, ignoreOrder: true);
        }
    }

    private static async Task<HttpResponseMessage> DeleteAsync(Setup setup, Guid contestId, uint? version = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{FixturesPath(setup)}/{contestId}");
        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }

        return await setup.Owner.SendAsync(request, Ct);
    }

    private static async Task DiscardRefusedAsync(Setup setup, Guid contestId, HttpStatusCode status, string code, uint? version = null)
    {
        using var response = await DeleteAsync(setup, contestId, version);
        await response.ShouldBeProblemAsync(status, code);
    }
}
