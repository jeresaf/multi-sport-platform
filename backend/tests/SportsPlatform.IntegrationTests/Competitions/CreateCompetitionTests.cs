using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.Organisations;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.OrganisationRequests;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Creating a competition (S09-T1a; D2): the fields, the enabled variant, the name check, the slug, the governing
/// organisation, the refusals on their field, the audit, two creates at once, the roles and the read-only tenant.
/// </summary>
public sealed class CreateCompetitionTests(PostgresFixture fixture) : CompetitionsTest(fixture)
{
    [Fact]
    public async Task A_competition_is_created_with_its_fields_and_read_back()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var association = await SaveOrganisationAsync(App.Services, kmsa, "Kampala Metro Sports Association", OrganisationType.Association);
        var body = MetroFootballLeague();
        body["name"] = "  Metro Football League ";
        body["shortName"] = " MFL ";
        body["governingOrganisationId"] = association.Id;
        body["description"] = "The association's senior men's league, two rounds a season.";

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var competition = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = competition.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().ShouldBe(CompetitionPath(id));
        response.Headers.ETag!.Tag.ShouldBe($"\"{competition.GetProperty("version").GetUInt32()}\"");
        competition.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["id", "variant", "name", "shortName", "slug", "governingOrganisation", "description", "status", "logo", "editions", "version"]);
        (competition.GetProperty("variant").GetString(), competition.GetProperty("name").GetString(),
                competition.GetProperty("shortName").GetString(), competition.GetProperty("slug").GetString())
            .ShouldBe((TestballFull, "Metro Football League", "MFL", "metro-football-league"));
        var governing = competition.GetProperty("governingOrganisation");
        (governing.GetProperty("id").GetGuid(), governing.GetProperty("displayName").GetString(), governing.GetProperty("status").GetString())
            .ShouldBe((association.Id, "Kampala Metro Sports Association", "ACTIVE"));
        competition.GetProperty("description").GetString().ShouldBe("The association's senior men's league, two rounds a season.");
        competition.GetProperty("status").GetString().ShouldBe("ACTIVE");
        competition.GetProperty("logo").ValueKind.ShouldBe(JsonValueKind.Null);

        (await owner.ReadJsonAsync(CompetitionPath(id), Ct)).GetRawText().ShouldBe(competition.GetRawText());
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        var saved = await context.Set<Competition>().AsNoTracking().Include(c => c.StatusHistory).SingleAsync(Ct);
        (saved.TenantId, saved.NameKey, saved.SortKey).ShouldBe((kmsa, "football league metro", "metro football league"));
        var created = saved.StatusHistory.ShouldHaveSingleItem();
        (created.FromStatus, created.ToStatus, created.Reason).ShouldBe((null, CompetitionStatus.Active, null));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldHaveSingleItem();
        (entry.ActionCode, entry.EntityType, entry.EntityId, entry.Outcome).ShouldBe(("competition.create", "Competition", id, AuditOutcome.Success));
    }

    // T1 acceptance: a variant the tenant hasn't enabled.
    [Fact]
    public async Task A_variant_the_tenant_has_not_enabled_is_refused()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var body = MetroFootballLeague();
        body["variant"] = Testhoop;

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "COMPETITION_SPORT_NOT_ENABLED");
        problem.GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("variant");
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Competition>().CountAsync(Ct)).ShouldBe(0);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldHaveSingleItem().ErrorCode.ShouldBe("COMPETITION_SPORT_NOT_ENABLED");
    }

    // T1 acceptance: a second competition with the same name key, whatever the case, accents, punctuation and word order.
    [Theory]
    [InlineData("Metro Football League")]
    [InlineData("metro  football league")]
    [InlineData("League, Metro Football")]
    [InlineData("Métro Football League")]
    public async Task A_second_competition_with_the_same_name_key_is_refused(string name)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var first = await CreateCompetitionAsync(owner, MetroFootballLeague());
        var body = MetroFootballLeague();
        body["name"] = name;

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_NAME_TAKEN");
        problem.GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("name");
        var heldBy = problem.GetProperty("heldBy");
        (heldBy.GetProperty("id").GetGuid(), heldBy.GetProperty("name").GetString())
            .ShouldBe((first.GetProperty("id").GetGuid(), "Metro Football League"));
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Competition>().CountAsync(Ct)).ShouldBe(1);
    }

    // D2: the name must differ only among the variant's competitions that aren't archived; the slug never repeats.
    [Fact]
    public async Task The_same_name_is_free_in_another_variant_and_beside_an_archived_competition()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        await TenantTestData.EnableSportAsync(App.Services, kmsa, TestballShort, Ct);
        var archived = await CreateCompetitionAsync(owner, MetroFootballLeague());
        await MoveCompetitionAsync(owner, archived.GetProperty("id").GetGuid(), "ARCHIVED", "Replaced by the new league");
        var sevens = MetroFootballLeague();
        sevens["variant"] = TestballShort;

        var again = await CreateCompetitionAsync(owner, MetroFootballLeague());
        var other = await CreateCompetitionAsync(owner, sevens);

        again.GetProperty("slug").GetString().ShouldBe("metro-football-league-2");
        other.GetProperty("slug").GetString().ShouldBe("metro-football-league-3");
        archived.GetProperty("slug").GetString().ShouldBe("metro-football-league");
    }

    [Fact]
    public async Task The_same_name_in_another_tenant_is_free()
    {
        var (_, kmsaOwner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (_, elsscOwner) = await TenantAsync("elssc", IdentityRoles.TenantOwner);
        await CreateCompetitionAsync(kmsaOwner, MetroFootballLeague());

        var elssc = await CreateCompetitionAsync(elsscOwner, MetroFootballLeague());

        elssc.GetProperty("slug").GetString().ShouldBe("metro-football-league");
    }

    [Fact]
    public async Task A_name_without_a_letter_or_a_digit_is_refused()
    {
        var (_, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var body = MetroFootballLeague();
        body["name"] = "- * -";

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "COMPETITION_NAME_INVALID");
        problem.GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("name");
    }

    [Theory]
    [InlineData("variant", null)]
    [InlineData("name", null)]
    [InlineData("name", "   ")]
    [InlineData("name", 101)]
    [InlineData("shortName", 31)]
    [InlineData("description", 1001)]
    public async Task The_shape_is_checked_on_each_field(string field, object? value)
    {
        var (_, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var body = MetroFootballLeague();
        body[field] = value is int length ? new string('m', length) : value;

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        problem.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("field").GetString()).ShouldContain(field);
    }

    [Fact]
    public async Task The_longest_texts_are_accepted_and_an_unknown_member_or_a_slug_is_refused()
    {
        var (_, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var longest = MetroFootballLeague();
        longest["name"] = "Metro " + new string('m', 94);
        longest["shortName"] = new string('m', 30);
        longest["description"] = new string('m', 1000);
        var withSlug = MetroFootballLeague();
        withSlug["slug"] = "mfl";

        await CreateCompetitionAsync(owner, longest);
        using var refused = await owner.PostAsJsonAsync(CompetitionsPath, withSlug, Ct);

        await refused.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
    }

    // Owner, S09-T1a plan: an organisation of the tenant that isn't archived (a dissolved one may have governed it).
    [Theory]
    [InlineData(OrganisationStatus.Active, true)]
    [InlineData(OrganisationStatus.Inactive, true)]
    [InlineData(OrganisationStatus.Suspended, true)]
    [InlineData(OrganisationStatus.Dissolved, true)]
    [InlineData(OrganisationStatus.Archived, false)]
    public async Task The_governing_organisation_is_one_of_the_tenant_s_that_is_not_archived(OrganisationStatus status, bool accepted)
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var association = await SaveOrganisationAsync(
            App.Services, kmsa, "Kampala Metro Sports Association", OrganisationType.Association, status: status);
        var body = MetroFootballLeague();
        body["governingOrganisationId"] = association.Id;

        using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);

        if (accepted)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        else
        {
            var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "COMPETITION_GOVERNING_ORGANISATION_INVALID");
            problem.GetProperty("errors")[0].GetProperty("field").GetString().ShouldBe("governingOrganisationId");
        }
    }

    [Fact]
    public async Task An_unknown_or_another_tenant_s_governing_organisation_is_refused()
    {
        var (_, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var elsscCircle = await SaveOrganisationAsync(App.Services, elssc, "Entebbe Lakeside Schools Sports Circle", OrganisationType.Association);

        foreach (var organisationId in new[] { Guid.CreateVersion7(), elsscCircle.Id })
        {
            var body = MetroFootballLeague();
            body["governingOrganisationId"] = organisationId;
            using var response = await owner.PostAsJsonAsync(CompetitionsPath, body, Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "COMPETITION_GOVERNING_ORGANISATION_INVALID");
        }
    }

    // D22's spirit: two creates of one name queue on the lock; the second is refused.
    [Fact]
    public async Task Two_creates_of_one_name_at_once_make_one_competition()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);

        var responses = await Task.WhenAll(
            owner.PostAsJsonAsync(CompetitionsPath, MetroFootballLeague(), Ct),
            owner.PostAsJsonAsync(CompetitionsPath, MetroFootballLeague(), Ct));

        responses.Select(r => r.StatusCode).OrderBy(s => s).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        await responses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_NAME_TAKEN");
        foreach (var response in responses)
        {
            response.Dispose();
        }

        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Competition>().CountAsync(Ct)).ShouldBe(1);
    }

    // D14: creating is the tenant's administrators' and a tenant-wide competition manager's.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.ResultsOfficer, false)]
    [InlineData(IdentityRoles.DataEntry, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    [InlineData(IdentityRoles.Scorer, false)]
    public async Task Only_those_who_manage_competitions_may_create_them(string role, bool allowed)
    {
        var (_, client) = await TenantAsync("kmsa", role);

        using var response = await client.PostAsJsonAsync(CompetitionsPath, MetroFootballLeague(), Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_read_only_tenant_reads_its_competitions_but_creates_none()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(
            App.Services, "kmsa", TenantStatus.Active, publicEnabled: false, withDomain: true, withSubscription: false, Ct);
        await TenantTestData.SavePeriodAsync(App.Services, kmsa, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), Ct, cancelReason: "Pilot paused");
        await TenantTestData.EnableSportAsync(App.Services, kmsa, TestballFull, Ct);
        var member = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var owner = App.ClientFor(member.UserId, kmsa);
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var create = await owner.PostAsJsonAsync(CompetitionsPath, MetroFootballLeague(), Ct);
        using var read = await owner.GetAsync(CompetitionPath(league.Id), Ct);
        using var list = await owner.GetAsync(CompetitionsPath, Ct);

        await create.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
