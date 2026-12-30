using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Competitions;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// The base of the fixtures' tests: a tenant with an edition and its entrants, its structure published through the API, and
/// the stored contests.
/// </summary>
public abstract class FixturesTest(PostgresFixture fixture) : EditionsTest(fixture)
{
    private static readonly JsonSerializerOptions _unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    protected static IReadOnlyList<string> TeamNames { get; } =
    [
        "Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC", "Kansanga Harriers FC", "Nakawa Nomads FC",
        "Kireka Kingfishers FC",
    ];

    protected static string StructurePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/structure";

    protected static string GeneratePath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/fixtures/generate";

    protected static Task<JsonElement> GenerateAsync(Setup setup) => PostOkAsync(setup.Owner, GeneratePath(setup), null);

    /// <summary>Draws and publishes the edition's structure.</summary>
    protected static async Task PublishAsync(Setup setup, object? draw = null)
    {
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/draw", draw ?? new { });
        await PostOkAsync(setup.Owner, $"{StructurePath(setup)}/publish", new { });
    }

    protected static async Task<JsonElement> PostOkAsync(HttpClient client, string path, object? body)
    {
        using var response = body is null ? await client.PostAsync(path, null, Ct) : await client.PostAsJsonAsync(path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>
    /// A tenant with football, a league with a direct-entry 2027 edition (a double round robin, or a knockout drawn by hand)
    /// and <paramref name="entrants"/> teams entered, each with the home venue <paramref name="homeVenues"/> gives for the
    /// tenant, in order (none past its end).
    /// </summary>
    protected async Task<Setup> SetUpAsync(int entrants, bool knockout = false, Func<Guid, Task<IReadOnlyList<Guid?>>>? homeVenues = null)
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
        var homes = homeVenues is null ? [] : await homeVenues(tenant);
        var (teams, registrations) = (new List<Guid>(), new List<Guid>());
        foreach (var name in TeamNames.Take(entrants))
        {
            teams.Add((await TeamRequests.SaveTeamAsync(App.Services, tenant, name, Football, homeVenueId: homes.ElementAtOrDefault(teams.Count))).Id);
            registrations.Add(IdOf(await EnterTeamAsync(owner, league, edition, teams[^1])));
        }

        return new(tenant, owner, league, edition, teams, registrations);
    }

    protected async Task<PublishedStructureView> StructureAsync(Setup setup)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(setup.Tenant);
        var edition = await scope.ServiceProvider.GetRequiredService<ICompetitionStructure>().GetAsync(setup.Edition, Ct);
        return edition.ShouldNotBeNull().Structure.ShouldNotBeNull();
    }

    protected async Task ExecuteAsync(Guid tenantId, Func<MatchOperationsDbContext, Task> change)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        await change(scope.ServiceProvider.GetRequiredService<MatchOperationsDbContext>());
    }

    protected async Task<List<Contest>> ContestsAsync(Guid tenantId)
    {
        List<Contest> contests = [];
        await ExecuteAsync(tenantId, async context => contests = await context.Set<Contest>().AsNoTracking()
            .Include(c => c.Participants)
            .OrderBy(c => c.StagePosition).ThenBy(c => c.RoundNumber).ThenBy(c => c.Sequence)
            .ToListAsync(Ct));
        return contests;
    }

    protected static string FixturesPath(Setup setup) => $"{EditionPath(setup.League, setup.Edition)}/fixtures";

    protected static Task<JsonElement> ReadAsync(Setup setup, string path = "") => setup.Owner.ReadJsonAsync(FixturesPath(setup) + path, Ct);

    protected static List<JsonElement> Items(JsonElement element, string name = "items") => [.. element.GetProperty(name).EnumerateArray()];

    protected static Guid Id(JsonElement fixture) => fixture.GetProperty("id").GetGuid();

    /// <summary>A fixture's own read as the list gives it: without its schedule versions and status changes.</summary>
    protected static string AsListed(JsonElement detail)
    {
        var listed = JsonObject.Create(detail)!;
        listed.Remove("scheduleVersions").ShouldBeTrue();
        listed.Remove("statusChanges").ShouldBeTrue();
        return listed.ToJsonString(_unescaped);
    }

    protected static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    protected async Task<Setup> GeneratedAsync(int entrants, Func<Guid, Task<IReadOnlyList<Guid?>>>? homeVenues = null)
    {
        var setup = await SetUpAsync(entrants, homeVenues: homeVenues);
        await PublishAsync(setup);
        await GenerateAsync(setup);
        return setup;
    }

    /// <summary>Publishes a contest with <paramref name="status"/> without its history; a postponed one has no date.</summary>
    protected async Task PublishContestAsync(Setup setup, Guid contestId, string status)
    {
        await ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             UPDATE operations.contests SET publication = 'PUBLISHED', status = 'NOT_STARTED', published_at = now(), schedule_version = 1,
               starts_at = now(), planned_end_at = now(), time_zone = 'Africa/Kampala', local_date = date '2027-02-06',
               started_at = NULL, rules_version = NULL, coverage = NULL
             WHERE id = {contestId}
             """,
            Ct));
        await SetStatusAsync(setup, contestId, status);
    }

    /// <summary>
    /// Gives a published contest <paramref name="status"/> without its history: a postponed one loses its date, and one being
    /// played has what its start would have fixed.
    /// </summary>
    protected Task SetStatusAsync(Setup setup, Guid contestId, string status)
    {
        var (postponed, playing) = (status == "POSTPONED", status is "LIVE" or "INTERRUPTED" or "SUSPENDED");
        return ExecuteAsync(setup.Tenant, context => context.Database.ExecuteSqlAsync(
            $"""
             UPDATE operations.contests SET status = {status},
               starts_at = CASE WHEN {postponed} THEN NULL ELSE starts_at END,
               planned_end_at = CASE WHEN {postponed} THEN NULL ELSE planned_end_at END,
               time_zone = CASE WHEN {postponed} THEN NULL ELSE time_zone END,
               local_date = CASE WHEN {postponed} THEN NULL ELSE local_date END,
               started_at = CASE WHEN {playing} THEN now() END,
               rules_version = CASE WHEN {playing} THEN 1 END,
               coverage = CASE WHEN {playing} THEN 'STANDARD' END
             WHERE id = {contestId}
             """,
            Ct));
    }

    /// <summary>How many statements wait for a row another transaction holds.</summary>
    protected static Task<int> WaitingOnRowsAsync(DbContext context) =>
        context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks l JOIN pg_stat_activity a USING (pid) WHERE l.locktype IN ('transactionid', 'tuple') AND NOT l.granted AND a.datname = current_database()")
            .SingleAsync(Ct);

    protected static string SchedulePath(Setup setup, Guid contestId) => $"{FixturesPath(setup)}/{contestId}/schedule";

    /// <summary>Schedules a draft over HTTP and answers it.</summary>
    protected static async Task<JsonElement> ScheduleAsync(Setup setup, Guid contestId, string? date, string? time, Guid? venueId = null)
    {
        using var response = await setup.Owner.PutAsJsonAsync(SchedulePath(setup, contestId), new { date, time, venueId }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>Adds an extra fixture between two of the setup's entrants, by their places in it, and answers it.</summary>
    protected static async Task<JsonElement> CreateAsync(Setup setup, Guid roundId, int home, int away)
    {
        using var response = await setup.Owner.PostAsJsonAsync(
            FixturesPath(setup),
            new { roundId, homeRegistrationId = setup.Registrations[home], awayRegistrationId = setup.Registrations[away] },
            Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    protected static List<(string?, string?, Guid?)> Conflicts(JsonElement fixture) =>
    [
        .. Items(fixture, "conflicts").Select(c =>
            (Text(c, "code"), Text(c, "severity"), c.GetProperty("other") is { ValueKind: JsonValueKind.Object } other ? Id(other) : (Guid?)null)),
    ];

    protected async Task<Guid> GroundAsync(Setup setup, string name) =>
        (await VenueRequests.SaveVenueAsync(App.Services, setup.Tenant, name, supportedVariants: [Football])).Id;

    /// <summary>Another competition of the tenant with the same teams and generated drafts.</summary>
    protected static async Task<Setup> SecondEditionAsync(Setup setup)
    {
        var league = await LeagueAsync(setup.Owner, "Kampala Metro Cup");
        var edition = IdOf(await CreateEditionAsync(setup.Owner, league, Edition2027()));
        var registrations = new List<Guid>();
        foreach (var team in setup.Teams)
        {
            registrations.Add(IdOf(await EnterTeamAsync(setup.Owner, league, edition, team)));
        }

        var second = setup with { League = league, Edition = edition, Registrations = registrations };
        await PublishAsync(second);
        await GenerateAsync(second);
        return second;
    }

    /// <summary>Starts the edition, so its fixtures can be published.</summary>
    protected static Task StartAsync(Setup setup) => PostOkAsync(setup.Owner, $"{EditionPath(setup.League, setup.Edition)}/start", new { });

    protected static string PublishPath(Setup setup) => $"{FixturesPath(setup)}/publish";

    /// <summary>Dates every contest without a clash: a round a week from the edition's first day.</summary>
    protected static async Task PlanAsync(Setup setup, IReadOnlyList<Contest> contests)
    {
        foreach (var contest in contests)
        {
            var day = new DateOnly(2027, 2, 6).AddDays(7 * (contest.RoundNumber - 1));
            await ScheduleAsync(setup, contest.Id, day.ToString("O", System.Globalization.CultureInfo.InvariantCulture), "14:00");
        }
    }

    /// <summary>A round robin's fixtures published, a round a week from 6 February 2027 at 14:00, at no venue.</summary>
    protected async Task<Setup> PublishedAsync(int entrants, Func<Setup, Task>? prepare = null)
    {
        var setup = await GeneratedAsync(entrants);
        await StartAsync(setup);
        await PlanAsync(setup, await ContestsAsync(setup.Tenant));
        await PostOkAsync(setup.Owner, PublishPath(setup), new { });
        await (prepare?.Invoke(setup) ?? Task.CompletedTask);
        return setup;
    }

    /// <summary>Runs <paramref name="work"/> in a scope of the tenant and counts the statements it sends to the database.</summary>
    protected async Task<(T Result, int Queries)> CountQueriesAsync<T>(Guid tenantId, Func<IServiceProvider, Task<T>> work)
    {
        using var request = new Activity("counted-queries").SetIdFormat(ActivityIdFormat.W3C);
        var queries = 0;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = started => queries += started.TraceId == request.TraceId ? 1 : 0,
        };
        ActivitySource.AddActivityListener(listener);
        request.Start();
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var result = await work(scope.ServiceProvider);
        return (result, queries);
    }

    protected sealed record Setup(Guid Tenant, HttpClient Owner, Guid League, Guid Edition, List<Guid> Teams, List<Guid> Registrations);
}
