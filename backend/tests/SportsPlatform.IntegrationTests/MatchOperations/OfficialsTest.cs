using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Platform.Domain.Audit;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>Officials of the tests, and the requests that assign, remove and read them (S11-T3).</summary>
public abstract class OfficialsTest(PostgresFixture fixture) : FixturesTest(fixture)
{
    protected const string Referee = "REFEREE";
    protected const string Assistant = "ASSISTANT_REFEREE";
    protected const string LicenceNumber = "KMSA-REF-0417";

    protected static DateOnly ValidUntil { get; } = new(2027, 6, 30);

    protected static string OfficialsPath(Guid contest) => $"/api/admin/v1/contests/{contest}/officials";

    protected static string RemovePath(Guid contest, Guid assignment) => $"{OfficialsPath(contest)}/{assignment}/remove";

    protected static async Task<List<JsonElement>> ListAsync(HttpClient client, Guid contest) =>
        Items(await client.ReadJsonAsync(OfficialsPath(contest), Ct));

    protected static (string?, string?, string?, string?, string?, string?) Summary(JsonElement official) => (
        Text(official.GetProperty("person"), "displayName"), Text(official, "role"), Text(official, "status"), Text(official, "grade"),
        Text(official, "licenceValidUntil"), official.GetProperty("removal") is { ValueKind: JsonValueKind.Object } removal ? Text(removal, "reason") : null);

    protected static string? FieldOf(JsonElement problem) => Text(Items(problem, "errors").ShouldHaveSingleItem(), "field");

    protected static async Task<JsonElement> AssignedAsync(HttpClient client, Guid contest, Guid person, string role)
    {
        using var response = await client.PostAsJsonAsync(OfficialsPath(contest), new { personId = person, role }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    protected static Task<JsonElement> AssignRefusedAsync(HttpClient client, Guid contest, Guid person, string role, string code) =>
        RefusedAsync(client, OfficialsPath(contest), new { personId = person, role }, HttpStatusCode.Conflict, code);

    protected static async Task<JsonElement> RefusedAsync(HttpClient client, string path, object body, HttpStatusCode status, string code)
    {
        using var response = await client.PostAsJsonAsync(path, body, Ct);
        return await response.ShouldBeProblemAsync(status, code);
    }

    protected static async Task ReadRefusedAsync(HttpClient client, Guid contest, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(OfficialsPath(contest), Ct);
        await response.ShouldBeProblemAsync(status, code);
    }

    protected static async Task RemoveAllAsync(HttpClient client, Guid contest)
    {
        foreach (var official in (await ListAsync(client, contest)).Where(o => Text(o, "status") == "ASSIGNED"))
        {
            await PostOkAsync(client, RemovePath(contest, Id(official)), new { reason = "Reassigned" });
        }
    }

    protected static Task<JsonElement> RescheduleAsync(Setup setup, Guid contest, DateTimeOffset local) => PostOkAsync(
        setup.Owner,
        $"{FixturesPath(setup)}/{contest}/reschedule",
        new { date = $"{local:yyyy-MM-dd}", time = $"{local:HH:mm}", reason = "The ground is shared", conflictsReviewed = true });

    /// <summary>A person with an active official profile holding <paramref name="roles"/>, licensed until <see cref="ValidUntil"/>.</summary>
    protected Task<Guid> OfficialAsync(Guid tenant, string firstName, string lastName, params string[] roles) =>
        LicensedAsync(tenant, firstName, lastName, ValidUntil, roles);

    /// <summary>As <see cref="OfficialAsync"/>, with the licence's last day, or none recorded.</summary>
    protected async Task<Guid> LicensedAsync(Guid tenant, string firstName, string lastName, DateOnly? validUntil, params string[] roles)
    {
        var person = RegistryTestData.NewPerson(new PersonBiodata(firstName, lastName));
        person.AddOfficialProfile(
            [.. roles.Select(role => new OfficialCapabilityDetails(Football, role, "Class 1", LicenceNumber, validUntil))],
            SystemActor.Instance,
            RegistryTestData.Now).IsSuccess.ShouldBeTrue();
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenant, out var context);
        context.Add(person);
        await context.SaveChangesAsync(Ct);
        return person.Id;
    }

    protected async Task ChangeAsync(Guid tenant, Guid personId, Func<Person, SportsPlatform.BuildingBlocks.Results.Result> change)
    {
        await using var scope = RegistryTestData.ScopeFor(App.Services, tenant, out var context);
        var person = await context.Set<Person>().Include(p => p.OfficialProfiles).ThenInclude(o => o.Capabilities).SingleAsync(p => p.Id == personId, Ct);
        change(person).IsSuccess.ShouldBeTrue();
        await context.SaveChangesAsync(Ct);
    }

    protected async Task<List<AuditEntry>> AuditEntriesAsync()
    {
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        return [.. (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode.StartsWith("contest.official.", StringComparison.Ordinal))];
    }
}
