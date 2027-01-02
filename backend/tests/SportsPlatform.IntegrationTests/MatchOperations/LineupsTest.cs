using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.TeamOperations;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Platform.Domain.Audit;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Hashing;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Features.Access;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>A contest whose sides have rosters and staff, and the requests that save and read their lineups (S11-T4).</summary>
public abstract class LineupsTest(PostgresFixture fixture) : FixturesTest(fixture)
{
    private static readonly string[] _firstNames =
        ["John", "Brian", "Isaac", "Samuel", "Patrick", "Daniel", "Moses", "Joseph", "Emmanuel", "Ronald", "Ivan", "Henry"];

    protected static string LineupPath(Guid contest, string side = "home") => $"/api/admin/v1/contests/{contest}/lineups/{side}";

    /// <summary>A side of the contest, with the address of its team's roster.</summary>
    protected static Side SideOf(Setup setup, Contest contest, ContestSide side = ContestSide.Home)
    {
        var participant = contest.Participants.Single(p => p.Side == side);
        return new Side(setup, participant.TeamId!.Value, participant.RegistrationId!.Value);
    }

    protected static async Task<string> RosterPathAsync(Side side) => RosterRequests.RosterPath(
        side.Setup.League,
        side.Setup.Edition,
        await RosterRequests.RosterIdAsync(side.Setup.Owner, side.Setup.League, side.Setup.Edition, side.Registration));

    /// <summary>A footballer of the team, on its roster with <paramref name="number"/>.</summary>
    protected async Task<Guid> PlayerAsync(Side side, string firstName, string lastName, string? number = null, DateOnly? born = null)
    {
        var person = await MembershipRequests.SavePlayerAsync(
            App.Services, side.Setup.Tenant, new PersonBiodata(firstName, lastName, DateOfBirth: born), Football);
        await RosterRequests.SaveMembershipAsync(App.Services, side.Setup.Tenant, side.Team, person.Id, Football, number, null);
        await RosterRequests.AddEntryAsync(side.Setup.Owner, await RosterPathAsync(side), new { personId = person.Id });
        return person.Id;
    }

    /// <summary>The team's roster submitted and approved: it needs as many players as the rules ask for.</summary>
    protected static async Task ApproveRosterAsync(Side side)
    {
        var path = await RosterPathAsync(side);
        var submitted = await PostOkAsync(side.Setup.Owner, $"{path}/submit", new { });
        if (Text(submitted, "status") == "SUBMITTED")
        {
            await PostOkAsync(side.Setup.Owner, $"{path}/approve", new { });
        }
    }

    /// <summary>Ends the person's membership of the team on its first day, which makes them ineligible.</summary>
    protected async Task EndMembershipAsync(Side side, Guid person)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(side.Setup.Tenant);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var membership = await context.Set<PlayerMembership>().SingleAsync(m => m.TeamId == side.Team && m.PersonId == person, Ct);
        membership.End(new MembershipEnding(new DateOnly(2026, 10, 1), MembershipEndReason.Released, null), SystemActor.Instance, App.Clock.GetUtcNow())
            .IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>A person on the team's staff from 1 January 2026.</summary>
    protected async Task<Guid> StaffAsync(Side side, string firstName, string lastName, string role)
    {
        var person = await StaffAssignmentRequests.SaveStaffAsync(
            App.Services, side.Setup.Tenant, new PersonBiodata(firstName, lastName), (Football, role));
        await StaffAssignmentRequests.AddStaffAsync(side.Setup.Owner, side.Team, new { personId = person.Id, role, startDate = "2026-01-01" });
        return person.Id;
    }

    protected static object Player(Guid person, string? number = null, string? position = null, params string[] roles) =>
        new { personId = person, shirtNumber = number, position, specialRoles = roles };

    protected static object Selection(object[]? starters = null, object[]? bench = null, object[]? staff = null, uint? version = null) =>
        new { starters = starters ?? [], bench = bench ?? [], staff = staff ?? [], version };

    protected static async Task<JsonElement> SavedAsync(HttpClient client, string path, object selection)
    {
        using var response = await client.PutAsJsonAsync(path, selection, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var lineup = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        response.Headers.ETag!.Tag.ShouldBe($"\"{VersionOf(lineup)}\"");
        return lineup;
    }

    protected static async Task<JsonElement> SaveRefusedAsync(HttpClient client, string path, object selection, HttpStatusCode status, string code)
    {
        using var response = await client.PutAsJsonAsync(path, selection, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    protected static uint VersionOf(JsonElement lineup) => lineup.GetProperty("version").GetUInt32();

    protected static List<Guid> PeopleOf(JsonElement lineup, string list) => [.. Items(lineup, list).Select(p => Id(p.GetProperty("person")))];

    protected static List<(string?, string?)> ErrorsOf(JsonElement problem) => [.. Items(problem, "errors").Select(e => (Text(e, "field"), Text(e, "code")))];

    protected async Task<HttpClient> MemberAsync(Setup setup, string mailbox, string role, AssignmentScope scope, Guid? id = null) =>
        App.ClientFor((await CreateMemberAsync(App.Services, setup.Tenant, mailbox, Ct, (role, scope, id))).UserId, setup.Tenant);

    /// <summary>Overrides the plan's <c>LIVE_SCORING</c>: off first, then on again.</summary>
    protected async Task SetLiveScoringAsync(Setup setup, bool on)
    {
        await ExecuteAsync(
            DatabaseRoles.App,
            $"SELECT set_config('app.tenant_id', '{setup.Tenant}', false); " +
            (on
                ? "UPDATE tenancy.tenant_entitlement_overrides SET value = '{\"enabled\": true}' WHERE entitlement_code = 'LIVE_SCORING'"
                : "INSERT INTO tenancy.tenant_entitlement_overrides (id, tenant_id, entitlement_code, value, reason, " +
                  "created_at, created_by, updated_at, updated_by) " +
                  $"VALUES ('{Guid.CreateVersion7()}', '{setup.Tenant}', 'LIVE_SCORING', '{{\"enabled\": false}}', 'Results only this season', " +
                  $"now(), '{TenantTestData.StaffId}', now(), '{TenantTestData.StaffId}')"));
        App.Services.GetRequiredService<TenantAccessCache>().Clear(setup.Tenant);
    }

    protected async Task<List<AuditEntry>> LineupAuditAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode.StartsWith("lineup.", StringComparison.Ordinal))];
    }

    /// <summary>A published contest whose home side has twelve eligible players on an approved roster.</summary>
    protected async Task<Team> TeamAsync(bool requiresApproval = false)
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
    protected async Task AmendAsync(Setup setup, string rule, JsonNode value)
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

    protected async Task<T> InTenantAsync<T>(Guid tenant, Func<MatchOperationsDbContext, Task<T>> query)
    {
        T found = default!;
        await ExecuteAsync(tenant, async context => found = await query(context));
        return found;
    }

    protected static object[] Starters(List<Guid> players) => [Player(players[0], "1", "GK", "CAPTAIN"), .. players[1..11].Select(p => Player(p))];

    protected static Task<JsonElement> MovedAsync(HttpClient client, string path, string move, JsonElement lineup) =>
        PostOkAsync(client, $"{path}/{move}", new { version = VersionOf(lineup) });

    protected static async Task<JsonElement> RefusedAsync(HttpClient client, string path, object body, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    protected static string OverridesPath(Guid contest) => $"/api/admin/v1/contests/{contest}/readiness/overrides";

    /// <summary>Assigns the person as the contest's referee.</summary>
    protected static async Task AssignAsync(Setup setup, Guid contest, Guid person)
    {
        using var response = await setup.Owner.PostAsJsonAsync($"/api/admin/v1/contests/{contest}/officials", new { personId = person, role = "REFEREE" }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
    }

    protected static Task<JsonElement> ContestAsync(Setup setup, Guid contest) => setup.Owner.ReadJsonAsync($"/api/admin/v1/contests/{contest}", Ct);

    /// <summary>Seven eligible players of the away side, approved as a short team.</summary>
    protected async Task ApproveAwayAsync(Setup setup, Guid contest)
    {
        var away = SideOf(setup, (await ContestsAsync(setup.Tenant)).Single(c => c.Id == contest), ContestSide.Away);
        var players = new List<Guid>();
        foreach (var name in new[] { "Allan", "Faruk", "Denis", "Peter", "Simon", "Martin", "George" })
        {
            players.Add(await PlayerAsync(away, name, "Mugisha", $"{players.Count + 1}", new DateOnly(1999, 8, 14)));
        }

        await ApproveRosterAsync(away);
        var path = LineupPath(contest, "away");
        object[] starters = [Player(players[0], "1", "GK", "CAPTAIN"), .. players[1..].Select(p => Player(p))];
        var saved = await SavedAsync(setup.Owner, path, Selection(starters));
        Text(await PostOkAsync(setup.Owner, $"{path}/submit", new { shortConfirmed = true, version = VersionOf(saved) }), "status").ShouldBe("APPROVED");
    }

    /// <summary>A person licensed to referee the contests.</summary>
    protected async Task<Guid> RefereeAsync(Setup setup)
    {
        var person = RegistryTestData.NewPerson(new PersonBiodata("Hassan", "Lubega"));
        person.AddOfficialProfile(
            [new OfficialCapabilityDetails(Football, "REFEREE", "Class 1", "KMSA-REF-0417", new DateOnly(2027, 6, 30))],
            SystemActor.Instance,
            RegistryTestData.Now).IsSuccess.ShouldBeTrue();
        await using var scope = RegistryTestData.ScopeFor(App.Services, setup.Tenant, out var context);
        context.Add(person);
        await context.SaveChangesAsync(Ct);
        return person.Id;
    }

    protected sealed record Team(Side Side, Guid Contest, string Path, List<Guid> Players);

    protected sealed record Side(Setup Setup, Guid Team, Guid Registration);
}
