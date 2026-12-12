using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.Organisations;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Registry.OrganisationRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Changing a competition (S09-T1a; D2): the details replaced whole, the name check, the governing organisation, the
/// fixed variant and slug, the archived competition, the version, the audit and the roles.
/// </summary>
public sealed class UpdateCompetitionTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    [Fact]
    public async Task The_details_are_replaced_and_the_variant_and_slug_stay()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var association = await SaveOrganisationAsync(App.Services, kmsa, "Kampala Metro Sports Association", OrganisationType.Association);
        var body = MetroFootballLeague();
        body["shortName"] = "MFL";
        body["description"] = "Senior men, two rounds.";
        var created = await CreateCompetitionAsync(owner, body);
        var id = created.GetProperty("id").GetGuid();

        using var response = await owner.PutAsJsonAsync(
            CompetitionPath(id), new { name = "Metro Premier League", governingOrganisationId = association.Id }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var updated = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (updated.GetProperty("name").GetString(), updated.GetProperty("slug").GetString(), updated.GetProperty("variant").GetString())
            .ShouldBe(("Metro Premier League", "metro-football-league", created.GetProperty("variant").GetString()));
        updated.GetProperty("shortName").ValueKind.ShouldBe(JsonValueKind.Null);
        updated.GetProperty("description").ValueKind.ShouldBe(JsonValueKind.Null);
        updated.GetProperty("governingOrganisation").GetProperty("id").GetGuid().ShouldBe(association.Id);
        updated.GetProperty("version").GetUInt32().ShouldNotBe(created.GetProperty("version").GetUInt32());
        response.Headers.ETag!.Tag.ShouldBe($"\"{updated.GetProperty("version").GetUInt32()}\"");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "competition.update");
        (entry.EntityType, entry.EntityId, entry.Outcome).ShouldBe(("Competition", id, AuditOutcome.Success));
    }

    [Fact]
    public async Task A_name_another_competition_of_the_variant_has_is_refused_and_its_own_name_is_kept()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");

        using var taken = await owner.PutAsJsonAsync(CompetitionPath(cup.Id), new { name = "League Metro Football" }, Ct);
        using var same = await owner.PutAsJsonAsync(CompetitionPath(league.Id), new { name = "Metro football league", shortName = "MFL" }, Ct);

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_NAME_TAKEN");
        problem.GetProperty("heldBy").GetProperty("id").GetGuid().ShouldBe(league.Id);
        same.StatusCode.ShouldBe(HttpStatusCode.OK, await same.Content.ReadAsStringAsync(Ct));
    }

    // The governing organisation is checked only when set or changed: one archived since stays.
    [Fact]
    public async Task A_governing_organisation_archived_since_is_kept_but_not_newly_set()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var association = await SaveOrganisationAsync(App.Services, kmsa, "Kampala Metro Sports Association", OrganisationType.Association);
        var archived = await SaveOrganisationAsync(
            App.Services, kmsa, "Kampala Schools Football Board", OrganisationType.Association, status: OrganisationStatus.Archived);
        var body = MetroFootballLeague();
        body["governingOrganisationId"] = association.Id;
        var league = await CreateCompetitionAsync(owner, body);
        var id = league.GetProperty("id").GetGuid();
        var registrar = await MemberAsync(kmsa, "kmsa", IdentityRoles.Registrar);
        using (var archive = await registrar.PostAsJsonAsync(
            $"{OrganisationsPath}/{association.Id}/status", new { status = "ARCHIVED", reason = "Merged into the national body" }, Ct))
        {
            archive.StatusCode.ShouldBe(HttpStatusCode.OK, await archive.Content.ReadAsStringAsync(Ct));
        }

        using var kept = await owner.PutAsJsonAsync(
            CompetitionPath(id), new { name = "Metro Football League", governingOrganisationId = association.Id }, Ct);
        using var newlySet = await owner.PutAsJsonAsync(
            CompetitionPath(id), new { name = "Metro Football League", governingOrganisationId = archived.Id }, Ct);

        kept.StatusCode.ShouldBe(HttpStatusCode.OK, await kept.Content.ReadAsStringAsync(Ct));
        (await kept.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("governingOrganisation").GetProperty("status").GetString()
            .ShouldBe("ARCHIVED");
        await newlySet.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "COMPETITION_GOVERNING_ORGANISATION_INVALID");
    }

    [Fact]
    public async Task An_archived_competition_takes_no_change()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League", status: CompetitionStatus.Archived);

        using var response = await owner.PutAsJsonAsync(CompetitionPath(league.Id), new { name = "Metro Premier League" }, Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
    }

    [Fact]
    public async Task A_stale_version_and_an_unknown_competition_are_refused()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await CreateCompetitionAsync(owner, MetroFootballLeague());
        var id = league.GetProperty("id").GetGuid();
        var version = league.GetProperty("version").GetUInt32();
        await MoveCompetitionAsync(owner, id, "INACTIVE", "No season this year");

        using var stale = await owner.PutAsJsonAsync(CompetitionPath(id), new { name = "Metro Premier League", version }, Ct);
        using var request = new HttpRequestMessage(HttpMethod.Put, CompetitionPath(id))
        {
            Content = JsonContent.Create(new { name = "Metro Premier League" }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using var staleIfMatch = await owner.SendAsync(request, Ct);
        using var unknown = await owner.PutAsJsonAsync(CompetitionPath(Guid.CreateVersion7()), new { name = "Metro Premier League" }, Ct);

        await stale.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_CONCURRENCY_CONFLICT");
        await staleIfMatch.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_CONCURRENCY_CONFLICT");
        await unknown.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
    }

    // D14: changing is the tenant's administrators' and the competition manager's.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.ResultsOfficer, false)]
    [InlineData(IdentityRoles.DataEntry, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    [InlineData(IdentityRoles.Scorer, false)]
    public async Task Only_those_who_manage_competitions_may_change_them(string role, bool allowed)
    {
        var (kmsa, client) = await TenantAsync("kmsa", role);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var update = await client.PutAsJsonAsync(CompetitionPath(league.Id), new { name = "Metro Premier League" }, Ct);
        using var move = await client.PostAsJsonAsync(
            CompetitionStatusPath(league.Id), new { status = "INACTIVE", reason = "No season this year" }, Ct);

        if (allowed)
        {
            update.StatusCode.ShouldBe(HttpStatusCode.OK);
            move.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await update.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            await move.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }
}
