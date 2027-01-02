using System.Net;
using System.Net.Http.Json;
using Npgsql;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Infrastructure;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>More changes at once than there are connections: they wait for their turn, and other requests go on.</summary>
public sealed class FixtureBurstTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task A_burst_of_changes_finishes_and_leaves_connections_for_other_requests()
    {
        var setup = await GeneratedAsync(entrants: 6);
        var contests = await ContestsAsync(setup.Tenant);
        await using var app = AppWith(pool: 10);
        using var owner = OwnerOf(app, setup);
        using (var warm = await owner.GetAsync(FixturesPath(setup), Ct))
        {
            warm.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var changes = Enumerable.Range(0, 30).Select(i => ScheduleAsync(owner, setup, contests[i % contests.Count].Id)).ToList();
        using var read = await owner.GetAsync(FixturesPath(setup), Ct);
        var answers = await Task.WhenAll(changes);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        answers.ShouldAllBe(status => status == HttpStatusCode.OK || status == HttpStatusCode.Conflict);
        answers.ShouldContain(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_change_whose_turn_does_not_come_is_busy_and_changes_nothing()
    {
        var setup = await GeneratedAsync(entrants: 2);
        var contest = (await ContestsAsync(setup.Tenant)).First();
        await using var app = AppWith(pool: 10, ("WriteLimits:PerTenant", "1"), ("WriteLimits:MaxWait", "00:00:01"));
        using var owner = OwnerOf(app, setup);

        // Someone else has the tenant's lock, so the first change keeps its place.
        await using var other = new NpgsqlConnection(Fixture.ConnectionString("sp_app"));
        await other.OpenAsync(Ct);
        await using var transaction = await other.BeginTransactionAsync(Ct);
        await using (var hold = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", other, transaction))
        {
            hold.Parameters.Add(new NpgsqlParameter { Value = $"operations.fixtures:{setup.Tenant}" });
            await hold.ExecuteNonQueryAsync(Ct);
        }

        var first = SendAsync(owner, setup, contest.Id);
        var second = SendAsync(owner, setup, contest.Id);
        var refused = await await Task.WhenAny(first, second);

        await refused.ShouldBeProblemAsync(HttpStatusCode.ServiceUnavailable, "PLATFORM_BUSY");
        refused.Headers.RetryAfter.ShouldNotBeNull();

        await transaction.RollbackAsync(Ct);
        var saved = 0;
        foreach (var answer in new[] { first, second })
        {
            using var response = await answer;
            saved += response.StatusCode == HttpStatusCode.OK ? 1 : 0;
        }

        saved.ShouldBe(1);
    }

    private TestApp AppWith(int pool, params (string Key, string Value)[] settings)
    {
        var all = Fixture.AppSettings.ToDictionary(s => s.Key, s => s.Value);

        // An application name of its own gives it a pool of its own.
        all["ConnectionStrings:App"] = new NpgsqlConnectionStringBuilder(Fixture.ConnectionString("sp_app"))
        {
            ApplicationName = $"burst-{Guid.CreateVersion7()}",
            MaxPoolSize = pool,
        }.ConnectionString;
        foreach (var (key, value) in settings)
        {
            all[key] = value;
        }

        var app = new TestApp(all);
        app.Authorization.UseIdentityRoles();
        return app;
    }

    private static HttpClient OwnerOf(TestApp app, Setup setup)
    {
        var client = app.CreateClient();
        foreach (var header in setup.Owner.DefaultRequestHeaders)
        {
            client.DefaultRequestHeaders.Remove(header.Key);
            client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        }

        return client;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient owner, Setup setup, Guid contest) =>
        owner.PutAsJsonAsync(SchedulePath(setup, contest), new { date = "2027-02-06", time = "14:00", venueId = (Guid?)null }, Ct);

    private static async Task<HttpStatusCode> ScheduleAsync(HttpClient owner, Setup setup, Guid contest)
    {
        using var response = await SendAsync(owner, setup, contest);
        return response.StatusCode;
    }
}
