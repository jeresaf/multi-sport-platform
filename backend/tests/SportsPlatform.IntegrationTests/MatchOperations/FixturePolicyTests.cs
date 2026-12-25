using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.TeamOperations;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.MatchOperations;

/// <summary>
/// The tenant's fixture rules (S10 D11, D17, D18): the defaults at version 0, the first change creating the row, versions,
/// bounds, isolation and roles.
/// </summary>
public sealed class FixturePolicyTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _path = "/api/admin/v1/fixture-policies";

    [Fact]
    public async Task A_tenant_without_rules_reads_the_defaults_at_version_0_and_the_first_change_creates_its_own()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantAdmin);
        await using var elssc = await MembershipTenant.CreateAsync(App, "elssc", IdentityRoles.TenantOwner);

        using var defaults = await kmsa.Client.GetAsync(_path, Ct);
        await RefusedAsync(kmsa.Client, Body("WARN", 120, "REFUSE", 30, version: 5));
        var changed = await PutAsync(kmsa.Client, Body("WARN", 120, "REFUSE", 30, version: 0));
        using var read = await kmsa.Client.GetAsync(_path, Ct);

        defaults.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe("\"0\"");
        Rules(await defaults.Content.ReadFromJsonAsync<JsonElement>(Ct)).ShouldBe(("REFUSE", 0, "WARN", 15, 0u));
        var version = changed.GetProperty("version").GetUInt32();
        version.ShouldNotBe(0u);
        Rules(changed).ShouldBe(("WARN", 120, "REFUSE", 30, version));
        Rules(await read.Content.ReadFromJsonAsync<JsonElement>(Ct)).ShouldBe(Rules(changed));
        read.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe($"\"{version}\"");
        Rules(await elssc.Client.GetFromJsonAsync<JsonElement>(_path, Ct)).ShouldBe(("REFUSE", 0, "WARN", 15, 0u));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "fixture_policy.update" && e.Outcome == AuditOutcome.Success);
        entry.EntityType.ShouldBe("FixturePolicy");
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("previousEntrantConflict").GetString(), metadata.GetProperty("entrantConflict").GetString(),
                metadata.GetProperty("previousVenueBufferMinutes").GetInt32(), metadata.GetProperty("venueBufferMinutes").GetInt32())
            .ShouldBe(("REFUSE", "WARN", 15, 30));
    }

    [Fact]
    public async Task A_change_needs_the_current_version()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantOwner);
        var first = (await PutAsync(kmsa.Client, Body("REFUSE", 60, "WARN", 15))).GetProperty("version").GetUInt32();

        var same = (await PutAsync(kmsa.Client, Body("REFUSE", 60, "WARN", 15, first))).GetProperty("version").GetUInt32();
        var second = (await PutAsync(kmsa.Client, Body("REFUSE", 90, "WARN", 15, first))).GetProperty("version").GetUInt32();

        same.ShouldBe(first, "a request that changes nothing saves nothing");
        second.ShouldNotBe(first);
        await RefusedAsync(kmsa.Client, Body("REFUSE", 0, "WARN", 15, first));
        await RefusedAsync(kmsa.Client, Body("REFUSE", 0, "WARN", 15, version: 0));
        await RefusedAsync(kmsa.Client, Body("REFUSE", 0, "WARN", 15), ifMatch: first);
        Rules(await kmsa.Client.GetFromJsonAsync<JsonElement>(_path, Ct)).ShouldBe(("REFUSE", 90, "WARN", 15, second));
    }

    // D17: the second waits for the first, then finds its row instead of the defaults.
    [Fact]
    public async Task Of_two_first_changes_at_once_one_wins()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantAdmin);

        var answers = await Task.WhenAll(
            kmsa.Client.PutAsJsonAsync(_path, Body("WARN", 10, "WARN", 15, version: 0), Ct),
            kmsa.Client.PutAsJsonAsync(_path, Body("WARN", 20, "WARN", 15, version: 0), Ct));

        answers.Select(a => a.StatusCode).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await answers.Single(a => a.StatusCode == HttpStatusCode.Conflict)
            .ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_POLICY_CONCURRENCY_CONFLICT");
        var won = await answers.Single(a => a.StatusCode == HttpStatusCode.OK).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Rules(await kmsa.Client.GetFromJsonAsync<JsonElement>(_path, Ct)).ShouldBe(Rules(won));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    [Fact]
    public async Task Every_rule_is_required_and_the_minutes_have_bounds()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantOwner);

        await InvalidAsync(new { }, "entrantConflict", "entrantGapMinutes", "venueConflict", "venueBufferMinutes");
        await InvalidAsync(Body("WARN", -1, "WARN", -1), "entrantGapMinutes", "venueBufferMinutes");
        await InvalidAsync(Body("WARN", 10_081, "WARN", 241), "entrantGapMinutes", "venueBufferMinutes");
        using var unknown = await kmsa.Client.PutAsJsonAsync(_path, Body("IGNORE", 0, "WARN", 15), Ct);
        await unknown.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
        Rules(await PutAsync(kmsa.Client, Body("WARN", 10_080, "WARN", 240))).Item2.ShouldBe(10_080);

        async Task InvalidAsync(object body, params string[] fields)
        {
            using var response = await kmsa.Client.PutAsJsonAsync(_path, body, Ct);
            var problem = await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
            problem.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldBe(fields, ignoreOrder: true);
        }
    }

    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.ResultsOfficer, false)]
    [InlineData(IdentityRoles.DataEntry, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Readers_of_the_team_rules_read_these_and_the_owner_and_admin_change_them(string role, bool changes)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", role);

        using var read = await kmsa.Client.GetAsync(_path, Ct);
        using var change = await kmsa.Client.PutAsJsonAsync(_path, Body("WARN", 0, "WARN", 15, version: 0), Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        if (changes)
        {
            change.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_scorer_reads_no_rules()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Scorer);

        using var read = await kmsa.Client.GetAsync(_path, Ct);

        await read.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
    }

    [Fact]
    public async Task A_read_only_tenant_reads_its_rules_but_changes_none()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(
            App.Services, "kmsa", TenantStatus.Active, publicEnabled: false, withDomain: true, withSubscription: false, Ct);
        await TenantTestData.SavePeriodAsync(App.Services, kmsa, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), Ct, cancelReason: "Pilot paused");
        var member = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var owner = App.ClientFor(member.UserId, kmsa);

        using var read = await owner.GetAsync(_path, Ct);
        using var change = await owner.PutAsJsonAsync(_path, Body("WARN", 0, "WARN", 15), Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
    }

    private static object Body(string entrantConflict, int entrantGapMinutes, string venueConflict, int venueBufferMinutes, uint? version = null) =>
        new { entrantConflict, entrantGapMinutes, venueConflict, venueBufferMinutes, version };

    private static (string?, int, string?, int, uint) Rules(JsonElement policy) =>
        (policy.GetProperty("entrantConflict").GetString(), policy.GetProperty("entrantGapMinutes").GetInt32(),
            policy.GetProperty("venueConflict").GetString(), policy.GetProperty("venueBufferMinutes").GetInt32(),
            policy.GetProperty("version").GetUInt32());

    private static async Task<JsonElement> PutAsync(HttpClient client, object body)
    {
        using var response = await client.PutAsJsonAsync(_path, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Headers.ETag.ShouldNotBeNull();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task RefusedAsync(HttpClient client, object body, uint? ifMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, _path) { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{ifMatch}\"");
        }

        using var response = await client.SendAsync(request, Ct);
        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "FIXTURE_POLICY_CONCURRENCY_CONFLICT");
    }
}
