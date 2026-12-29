using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Hashing;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>Submitting, approving, returning and changing a lineup late, and the history each leaves (S11-T4b; D6, D8).</summary>
public sealed class LineupMovesTests(PostgresFixture fixture) : LineupsTest(fixture)
{
    private static readonly string[] _firstNames =
        ["John", "Brian", "Isaac", "Samuel", "Patrick", "Daniel", "Moses", "Joseph", "Emmanuel", "Ronald", "Ivan", "Henry"];

    [Fact]
    public async Task Without_approval_a_submitted_lineup_is_approved_and_can_be_returned()
    {
        var team = await TeamAsync();
        var (setup, path, players) = (team.Side.Setup, team.Path, team.Players);
        await RefusedAsync(setup.Owner, path + "/submit", new { }, HttpStatusCode.Conflict, "LINEUP_STATUS_INVALID");
        var draft = await SavedAsync(setup.Owner, path, Selection(Starters(players), [Player(players[11])]));
        (draft.GetProperty("revision").GetInt32(), draft.GetProperty("shortConfirmed").GetBoolean()).ShouldBe((0, false));

        await RefusedAsync(setup.Owner, path + "/submit", new { }, HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");
        var approved = await MovedAsync(setup.Owner, path, "submit", draft);
        (Text(approved, "status"), approved.GetProperty("revision").GetInt32(), approved.GetProperty("problems").ValueKind)
            .ShouldBe(("APPROVED", 1, JsonValueKind.Null));
        VersionOf(approved).ShouldNotBe(VersionOf(draft));
        await RefusedAsync(setup.Owner, path + "/approve", new { version = VersionOf(approved) }, HttpStatusCode.Conflict, "LINEUP_STATUS_INVALID");
        await SaveRefusedAsync(setup.Owner, path, Selection(version: VersionOf(approved)), HttpStatusCode.Conflict, "LINEUP_STATUS_INVALID");
        var first = await RevisionAsync(setup, 1);

        ErrorsOf(await RefusedAsync(
                setup.Owner, path + "/return", new { reason = " ", version = VersionOf(approved) }, HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("reason", "VALIDATION_REASON_REQUIRED")]);
        var returned = await PostOkAsync(setup.Owner, path + "/return", new { reason = " Wrong captain ", version = VersionOf(approved) });
        Text(returned, "status").ShouldBe("DRAFT");
        PeopleOf(returned, "starters").ShouldBe(players[..11]);

        object[] changed = [Player(players[0], "1", "GK"), Player(players[1], roles: "CAPTAIN"), .. players[2..11].Select(p => Player(p))];
        var again = await MovedAsync(setup.Owner, path, "submit", await SavedAsync(setup.Owner, path, Selection(changed, version: VersionOf(returned))));
        again.GetProperty("revision").GetInt32().ShouldBe(2);

        // The first submission is as it was, to the byte, and nobody can change it.
        (await RevisionAsync(setup, 1)).ShouldBe(first);
        (await RevisionAsync(setup, 2)).ShouldNotBe(first);
        await Should.ThrowAsync<Exception>(() => ExecuteAsync(
            setup.Tenant, context => context.Database.ExecuteSqlAsync($"UPDATE operations.contest_lineup_revisions SET canonical_json = '{{}}'", Ct)));
        (await HistoryAsync(setup)).ShouldBe(
        [
            (1, LineupStatus.Draft, LineupStatus.Approved, null), (1, LineupStatus.Approved, LineupStatus.Draft, "Wrong captain"),
            (2, LineupStatus.Draft, LineupStatus.Approved, null),
        ]);

        var audit = (await LineupAuditAsync()).Where(e => e.Outcome == AuditOutcome.Success).ToList();
        audit.Select(e => e.ActionCode).ShouldBe(["lineup.update", "lineup.submit", "lineup.return", "lineup.update", "lineup.submit"], ignoreOrder: true);
        audit.Single(e => e.ActionCode == "lineup.return").Reason.ShouldBe("Wrong captain");
    }

    [Fact]
    public async Task With_approval_a_manager_decides_and_the_lineup_is_checked_again()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, path, players) = (team.Side.Setup, team.Path, team.Players);
        using var patrick = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, team.Contest);
        using var ruth = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        var draft = await SavedAsync(patrick, path, Selection(Starters(players), [Player(players[11])]));

        await RefusedAsync(ruth, path + "/submit", new { version = VersionOf(draft) }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        var submitted = await MovedAsync(patrick, path, "submit", draft);
        Text(submitted, "status").ShouldBe("SUBMITTED");
        Items(submitted, "problems").ShouldBeEmpty();
        await RefusedAsync(patrick, path + "/approve", new { version = VersionOf(submitted) }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(
            patrick, path + "/return", new { reason = "Wrong captain", version = VersionOf(submitted) }, HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");

        // The rules and a player change before the decision: every problem in one answer, and nothing moves.
        await EndMembershipAsync(team.Side, players[1]);
        await AmendAsync(setup, "bench_max", 0);
        var refused = await RefusedAsync(
            setup.Owner, path + "/approve", new { version = VersionOf(submitted) }, HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID");
        ErrorsOf(refused).ShouldBe([("bench", "LINEUP_BENCH_TOO_MANY"), ("starters[1].personId", "LINEUP_PLAYER_INELIGIBLE")]);
        var waiting = await setup.Owner.ReadJsonAsync(path, Ct);
        (Text(waiting, "status"), VersionOf(waiting), Items(waiting, "problems").Count).ShouldBe(("SUBMITTED", VersionOf(submitted), 2));

        var audited = (await LineupAuditAsync()).Single(e => e.ActionCode == "lineup.approve" && e.ErrorCode == "LINEUP_INVALID");
        audited.Outcome.ShouldNotBe(AuditOutcome.Success);
        audited.EntityId.ShouldNotBeNull();

        // Sent back, put right and submitted again under the new rules.
        var returned = await PostOkAsync(setup.Owner, path + "/return", new { reason = "Brian has left", version = VersionOf(waiting) });
        object[] starters = [Player(players[0], "1", "GK", "CAPTAIN"), .. players[2..12].Select(p => Player(p))];
        submitted = await MovedAsync(patrick, path, "submit", await SavedAsync(patrick, path, Selection(starters, version: VersionOf(returned))));
        var approved = await MovedAsync(setup.Owner, path, "approve", submitted);
        (Text(approved, "status"), approved.GetProperty("revision").GetInt32()).ShouldBe(("APPROVED", 2));
        (await HistoryAsync(setup)).Select(h => (h.Revision, h.To)).ShouldBe(
            [(1, LineupStatus.Submitted), (1, LineupStatus.Draft), (2, LineupStatus.Submitted), (2, LineupStatus.Approved)]);
        var versions = await InTenantAsync(setup.Tenant, context => context.Set<ContestLineupRevision>().OrderBy(r => r.Revision).Select(r => r.RulesVersion).ToListAsync(Ct));
        versions[1].ShouldBe(versions[0] + 1);
    }

    [Fact]
    public async Task A_short_team_is_confirmed_once_and_one_short_since_then_is_refused()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, path, players) = (team.Side.Setup, team.Path, team.Players);
        var tooFew = await SavedAsync(setup.Owner, path, Selection(Starters(players)[..6]));
        ErrorsOf(await RefusedAsync(
                setup.Owner, path + "/submit", new { shortConfirmed = true, version = VersionOf(tooFew) }, HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_STARTERS_TOO_FEW")]);

        var seven = await SavedAsync(setup.Owner, path, Selection(Starters(players)[..7], version: VersionOf(tooFew)));
        ErrorsOf(await RefusedAsync(
                setup.Owner, path + "/submit", new { version = VersionOf(seven) }, HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_SHORT")]);
        var submitted = await PostOkAsync(setup.Owner, path + "/submit", new { shortConfirmed = true, version = VersionOf(seven) });
        submitted.GetProperty("shortConfirmed").GetBoolean().ShouldBeTrue();
        Items(submitted, "problems").ShouldBeEmpty();
        var approved = await MovedAsync(setup.Owner, path, "approve", submitted);

        // A full team needs no confirmation, and keeps none; more starters asked for since then makes it short.
        var returned = await PostOkAsync(setup.Owner, path + "/return", new { reason = "Four more arrived", version = VersionOf(approved) });
        returned.GetProperty("shortConfirmed").GetBoolean().ShouldBeFalse();
        var full = await SavedAsync(setup.Owner, path, Selection(Starters(players), version: VersionOf(returned)));
        submitted = await PostOkAsync(setup.Owner, path + "/submit", new { shortConfirmed = true, version = VersionOf(full) });
        submitted.GetProperty("shortConfirmed").GetBoolean().ShouldBeFalse();
        await AmendAsync(setup, "starters", 12);
        ErrorsOf(await RefusedAsync(
                setup.Owner, path + "/approve", new { version = VersionOf(submitted) }, HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_SHORT")]);
    }

    [Fact]
    public async Task A_player_added_to_the_roster_again_keeps_the_entry_they_have_at_each_check()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, path, brian) = (team.Side.Setup, team.Path, team.Players[1]);
        var draft = await SavedAsync(setup.Owner, path, Selection(Starters(team.Players)));
        var atSave = EntryOf(draft);

        await AddAgainAsync();
        var submitted = await MovedAsync(setup.Owner, path, "submit", draft);
        var atSubmission = EntryOf(submitted);
        atSubmission.ShouldNotBe(atSave);
        await AddAgainAsync();
        var approved = await MovedAsync(setup.Owner, path, "approve", submitted);
        EntryOf(approved).ShouldNotBe(atSubmission);

        EntryOf(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBe(EntryOf(approved));
        var revision = await InTenantAsync(setup.Tenant, context => context.Set<ContestLineupRevision>().AsNoTracking().SingleAsync(Ct));
        JsonNode.Parse(revision.CanonicalJson)!["starters"]![1]!["rosterEntryId"]!.GetValue<Guid>().ShouldBe(atSubmission);

        await AddAgainAsync();
        var late = await PostOkAsync(setup.Owner, path + "/late-change", new
        {
            reason = "Entered on the roster again",
            starters = Starters(team.Players),
            bench = Array.Empty<object>(),
            staff = Array.Empty<object>(),
            version = VersionOf(approved),
        });
        late.GetProperty("revision").GetInt32().ShouldBe(2);
        EntryOf(late).ShouldNotBe(EntryOf(approved));

        static Guid EntryOf(JsonElement lineup) => Items(lineup, "starters")[1].GetProperty("rosterEntryId").GetGuid();

        async Task AddAgainAsync()
        {
            var roster = await RosterPathAsync(team.Side);
            await PostOkAsync(setup.Owner, $"{roster}/lock", new { });
            await PostOkAsync(setup.Owner, $"{roster}/reopen", new { reason = "An entry was wrong" });
            var entry = Id(RosterRequests.EntryOf(await setup.Owner.ReadJsonAsync(roster, Ct), brian));
            await PostOkAsync(setup.Owner, $"{roster}/entries/{entry}/remove", new { reason = "Entered by mistake" });
            await RosterRequests.AddEntryAsync(setup.Owner, roster, new { personId = brian });
            await ApproveRosterAsync(team.Side);
        }
    }

    [Fact]
    public async Task A_late_change_needs_a_reason_and_leaves_the_earlier_revision_as_it_was()
    {
        var team = await TeamAsync(requiresApproval: true);
        var (setup, path, players) = (team.Side.Setup, team.Path, team.Players);
        using var patrick = await MemberAsync(setup, "patrick.opio@kmsa.example", IdentityRoles.Scorer, AssignmentScope.Contest, team.Contest);
        using var ruth = await MemberAsync(setup, "ruth.akello@kmsa.example", IdentityRoles.Viewer, AssignmentScope.Tenant);
        var history = await setup.Owner.ReadJsonAsync(path + "/history", Ct);
        (Items(history, "revisions").Count, Items(history, "statusChanges").Count).ShouldBe((0, 0));
        var submitted = await MovedAsync(
            patrick, path, "submit", await SavedAsync(patrick, path, Selection(Starters(players), [Player(players[11])])));
        object[] changed = [.. Starters(players)[..10], Player(players[11])];
        await RefusedAsync(patrick, path + "/late-change", Late(changed, submitted), HttpStatusCode.Conflict, "LINEUP_STATUS_INVALID");
        var approved = await MovedAsync(setup.Owner, path, "approve", submitted);
        var first = await RevisionAsync(setup, 1);

        await RefusedAsync(ruth, path + "/late-change", Late(changed, approved), HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        await RefusedAsync(patrick, path + "/late-change", Late(changed, submitted), HttpStatusCode.Conflict, "LINEUP_CONCURRENCY_CONFLICT");
        ErrorsOf(await RefusedAsync(
                patrick, path + "/late-change", Late(changed, approved, reason: null), HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("reason", "VALIDATION_REASON_REQUIRED")]);

        // Someone nobody knows, an unknown position and a short team: one answer.
        var stranger = Guid.CreateVersion7();
        object[] wrong = [.. Starters(players)[..8], Player(players[8], position: "SWEEPER_KEEPER"), Player(stranger)];
        ErrorsOf(await RefusedAsync(patrick, path + "/late-change", Late(wrong, approved), HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_SHORT"), ("starters[8].position", "LINEUP_POSITION_UNKNOWN"), ("starters[9].personId", "LINEUP_PLAYER_NOT_ON_ROSTER")]);
        VersionOf(await setup.Owner.ReadJsonAsync(path, Ct)).ShouldBe(VersionOf(approved));

        var late = await PostOkAsync(patrick, path + "/late-change", Late(changed, approved));
        (Text(late, "status"), late.GetProperty("revision").GetInt32()).ShouldBe(("APPROVED", 2), "no second approval");
        PeopleOf(late, "starters").ShouldBe([.. players[..10], players[11]]);
        VersionOf(late).ShouldNotBe(VersionOf(approved));
        var same = await PostOkAsync(patrick, path + "/late-change", Late(changed, late));
        (same.GetProperty("revision").GetInt32(), VersionOf(same)).ShouldBe((2, VersionOf(late)));
        (await RevisionAsync(setup, 1)).ShouldBe(first);

        history = await ruth.ReadJsonAsync(path + "/history", Ct);
        var revisions = Items(history, "revisions");
        revisions.Select(r => (r.GetProperty("revision").GetInt32(), Text(r, "kind"), Text(r, "reason")))
            .ShouldBe([(2, "LATE_CHANGE", "Hurt in the warm-up"), (1, "SUBMIT", null)]);
        PeopleOf(revisions[0], "starters").ShouldBe(PeopleOf(late, "starters"));
        PeopleOf(revisions[1], "starters").ShouldBe(players[..11]);
        PeopleOf(revisions[1], "bench").ShouldBe([players[11]]);
        Text(Items(revisions[1], "starters")[0].GetProperty("person"), "displayName").ShouldBe("John Okello");
        Items(history, "statusChanges").Select(c => (Text(c, "from"), Text(c, "to"))).ShouldBe([("SUBMITTED", "APPROVED"), ("DRAFT", "SUBMITTED")]);

        // The change, and the one that changed nothing.
        var audit = (await LineupAuditAsync()).Where(e => e.ActionCode == "lineup.late_change" && e.Outcome == AuditOutcome.Success).ToList();
        audit.Select(e => e.Reason).ShouldBe(["Hurt in the warm-up", "Hurt in the warm-up"]);
        audit.Select(e => JsonNode.Parse(e.Metadata!)!).Select(m => (m["fromRevision"]!.GetValue<int>(), m["revision"]!.GetValue<int>()))
            .ShouldBe([(1, 2), (2, 2)], ignoreOrder: true);

        using var unknown = await setup.Owner.GetAsync(LineupPath(Guid.CreateVersion7()) + "/history", Ct);
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "CONTEST_NOT_FOUND");
        await PublishContestAsync(setup, team.Contest, "LIVE");
        await RefusedAsync(patrick, path + "/late-change", Late(Starters(players), late), HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        Items(await setup.Owner.ReadJsonAsync(path + "/history", Ct), "revisions").Count.ShouldBe(2);

        static object Late(object[] starters, JsonElement lineup, string? reason = " Hurt in the warm-up ") =>
            new { reason, starters, bench = Array.Empty<object>(), staff = Array.Empty<object>(), version = VersionOf(lineup) };
    }

    [Fact]
    public async Task A_late_change_to_a_short_team_is_confirmed_again()
    {
        var team = await TeamAsync();
        var (setup, path, players) = (team.Side.Setup, team.Path, team.Players);
        var approved = await MovedAsync(setup.Owner, path, "submit", await SavedAsync(setup.Owner, path, Selection(Starters(players))));

        ErrorsOf(await RefusedAsync(setup.Owner, path + "/late-change", Late(10, approved, confirmed: false), HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID"))
            .ShouldBe([("starters", "LINEUP_SHORT")]);
        var ten = await PostOkAsync(setup.Owner, path + "/late-change", Late(10, approved, confirmed: true));
        ten.GetProperty("shortConfirmed").GetBoolean().ShouldBeTrue();
        await RefusedAsync(setup.Owner, path + "/late-change", Late(9, ten, confirmed: false), HttpStatusCode.UnprocessableEntity, "LINEUP_INVALID");
        var full = await PostOkAsync(setup.Owner, path + "/late-change", Late(11, ten, confirmed: true));
        (full.GetProperty("shortConfirmed").GetBoolean(), full.GetProperty("revision").GetInt32()).ShouldBe((false, 3));

        object Late(int starters, JsonElement lineup, bool confirmed) => new
        {
            reason = "Stuck in traffic",
            starters = Starters(players)[..starters],
            bench = Array.Empty<object>(),
            staff = Array.Empty<object>(),
            shortConfirmed = confirmed,
            version = VersionOf(lineup),
        };
    }

    [Fact]
    public async Task A_lineup_moves_only_while_the_contest_waits_to_start()
    {
        var team = await TeamAsync();
        var (setup, path) = (team.Side.Setup, team.Path);
        var draft = await SavedAsync(setup.Owner, path, Selection(Starters(team.Players)));
        foreach (var status in new[] { "POSTPONED", "LIVE" })
        {
            await PublishContestAsync(setup, team.Contest, status);
            await RefusedAsync(setup.Owner, path + "/submit", new { version = VersionOf(draft) }, HttpStatusCode.Conflict, "CONTEST_STATUS_INVALID");
        }

        await PublishContestAsync(setup, team.Contest, "DELAYED");

        // Two people submit what both have read: one wins.
        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            using var response = await setup.Owner.PostAsJsonAsync(path + "/submit", new { version = VersionOf(draft) }, Ct);
            return response.StatusCode;
        }));
        answers.ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], ignoreOrder: true);
        (await HistoryAsync(setup)).Count.ShouldBe(1);
    }

    /// <summary>A published contest whose home side has twelve eligible players on an approved roster.</summary>
    private async Task<Team> TeamAsync(bool requiresApproval = false)
    {
        var setup = await PublishedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant))[0];
        var home = SideOf(setup, contest);
        var players = new List<Guid>();
        foreach (var (index, name) in _firstNames.Index())
        {
            players.Add(await PlayerAsync(home, name, "Okello", $"{index + 1}", new DateOnly(1998, 4, 2)));
        }

        if (requiresApproval)
        {
            await AmendAsync(setup, "requires_approval", true);
        }

        await RosterRequests.LowerRosterMinimumAsync(App.Services, setup.Tenant, setup.Edition);
        await ApproveRosterAsync(home);
        return new Team(home, contest.Id, LineupPath(contest.Id), players);
    }

    /// <summary>
    /// A new version of the edition's rules with one <c>lineup</c> value changed. Through the domain: the templates let a tenant
    /// amend the bench only, and none asks for approval.
    /// </summary>
    private async Task AmendAsync(Setup setup, string rule, JsonNode value)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var edition = await context.Set<Edition>().SingleAsync(e => e.Id == setup.Edition, Ct);
        var rules = JsonNode.Parse(edition.RulesCanonicalJson)!;
        rules["lineup"]![rule] = value;
        edition.AmendRules(
            new EditionRules(
                edition.RulesTemplateCode, edition.RulesTemplateVersion, edition.RulesFormatCode, edition.RulesFormatVersion,
                edition.RulesParametersJson, edition.RulesOverridesJson, CanonicalJson.Serialize(rules), CanonicalJson.Hash(rules)),
            "Board decision, 12 October", SystemActor.Instance, App.Clock.GetUtcNow()).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    private async Task<T> InTenantAsync<T>(Guid tenant, Func<MatchOperationsDbContext, Task<T>> query)
    {
        T found = default!;
        await ExecuteAsync(tenant, async context => found = await query(context));
        return found;
    }

    private static object[] Starters(List<Guid> players) => [Player(players[0], "1", "GK", "CAPTAIN"), .. players[1..11].Select(p => Player(p))];

    private static Task<JsonElement> MovedAsync(HttpClient client, string path, string move, JsonElement lineup) =>
        PostOkAsync(client, $"{path}/{move}", new { version = VersionOf(lineup) });

    private static async Task<JsonElement> RefusedAsync(HttpClient client, string path, object body, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    private Task<string> RevisionAsync(Setup setup, int revision) => InTenantAsync(setup.Tenant, context => context.Database
        .SqlQuery<string>($"SELECT r::text AS \"Value\" FROM operations.contest_lineup_revisions r WHERE revision = {revision}")
        .SingleAsync(Ct));

    private Task<List<(int Revision, LineupStatus From, LineupStatus To, string? Reason)>> HistoryAsync(Setup setup) => InTenantAsync(
        setup.Tenant,
        async context => (await context.Set<ContestLineupStatusChange>().AsNoTracking().OrderBy(c => c.Id).ToListAsync(Ct))
            .Select(c => (c.Revision, c.FromStatus, c.ToStatus, c.Reason)).ToList());

    private sealed record Team(Side Side, Guid Contest, string Path, List<Guid> Players);
}
