using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using SportsPlatform.UnitTests.Platform.Media;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// The public competition reads (S10-T5a; D21): only competitions that aren't archived and have an edition that has left
/// draft, their public editions, <c>PUBLIC</c> fields only, the sport filter and the cursor, the cache headers, and
/// nothing for another tenant's host or a site that isn't public.
/// </summary>
public sealed class PublicCompetitionTests(PostgresFixture fixture) : RegistryImageTest(fixture)
{
    private const string _competitions = "/api/public/v1/competitions";
    private const string _kmsaHost = "kmsa.localhost";
    private const string _elsscHost = "elssc.localhost";

    // Allow-lists: a new field must be added here on purpose.
    private static readonly string[] _itemFields = ["id", "name", "shortName", "slug", "variant", "logo"];
    private static readonly string[] _editionFields = ["id", "label", "slug", "startDate", "endDate", "status"];

    [Fact]
    public async Task A_competition_is_read_by_ID_or_slug_with_its_public_editions_newest_first()
    {
        var (kmsa, owner) = await PublicTenantAsync("kmsa");
        var league = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var opened = await SaveEditionAsync(
            App.Services, kmsa, league.Id, "2026", EditionStatus.RegistrationClosed, startDate: new DateOnly(2026, 2, 7));
        var next = await SaveEditionAsync(App.Services, kmsa, league.Id, "2027", EditionStatus.RegistrationOpen);
        await SaveEditionAsync(App.Services, kmsa, league.Id, "2028 plans");
        await SaveEditionAsync(App.Services, kmsa, league.Id, "2025 dropped", EditionStatus.Cancelled);
        await CancelEditionAsync(owner, league.Id, opened.Id, "The grounds closed");

        var byId = await PublicAsync($"{_competitions}/{league.Id}");
        var bySlug = await PublicAsync($"{_competitions}/{league.Slug}");

        byId.Status.ShouldBe(StatusCodes.Status200OK, byId.Body);
        bySlug.Body.ShouldBe(byId.Body);
        FieldsOf(byId.Json).ShouldBe([.. _itemFields, "editions"]);
        (byId.Json.GetProperty("name").GetString(), byId.Json.GetProperty("variant").GetString(), byId.Json.GetProperty("logo").ValueKind)
            .ShouldBe(("Metro Football League", TestballFull, JsonValueKind.Null));
        var editions = byId.Json.GetProperty("editions").EnumerateArray().ToList();
        // The draft isn't public, nor is the one cancelled as a draft; one cancelled after it opened stays.
        editions.Select(e => (e.GetProperty("id").GetGuid(), e.GetProperty("status").GetString()))
            .ShouldBe([(next.Id, "REGISTRATION_OPEN"), (opened.Id, "CANCELLED")]);
        editions.ShouldAllBe(e => FieldsOf(e).SequenceEqual(_editionFields));
        (editions[0].GetProperty("label").GetString(), editions[0].GetProperty("slug").GetString(),
                editions[0].GetProperty("startDate").GetString(), editions[0].GetProperty("endDate").GetString())
            .ShouldBe(("2027", next.Slug, "2027-02-06", "2027-11-27"));
        byId.Body.ShouldNotContain("The grounds closed");

        byId.Headers.CacheControl.ToString().ShouldBe("public, max-age=60");
        (await PublicAsync($"{_competitions}/{league.Slug}", ("If-None-Match", byId.Headers.ETag.ToString()))).Status
            .ShouldBe(StatusCodes.Status304NotModified);
    }

    [Fact]
    public async Task A_competition_without_a_public_edition_an_archived_one_and_another_tenants_are_not_public()
    {
        var (kmsa, owner) = await PublicTenantAsync("kmsa");
        await PublicTenantAsync("elssc");
        var league = await SavePublicCompetitionAsync(kmsa, "Metro Football League");
        var empty = await SaveCompetitionAsync(App.Services, kmsa, "Metro Charity Shield");
        var draft = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup");
        await SaveEditionAsync(App.Services, kmsa, draft.Id, "2027");
        var dropped = await SaveCompetitionAsync(App.Services, kmsa, "Metro Veterans Cup");
        await SaveEditionAsync(App.Services, kmsa, dropped.Id, "2027", EditionStatus.Cancelled);
        var archived = await SavePublicCompetitionAsync(kmsa, "Metro Women's League");
        await MoveCompetitionAsync(owner, archived.Id, "ARCHIVED", "Merged into the league");
        var inactive = await SavePublicCompetitionAsync(kmsa, "Metro Friendlies");
        await MoveCompetitionAsync(owner, inactive.Id, "INACTIVE", "No friendlies this year");

        var list = await PublicAsync(_competitions);

        list.Headers.CacheControl.ToString().ShouldBe("public, max-age=60");
        Ids(list.Json).ShouldBe([league.Id, inactive.Id]);
        list.Json.GetProperty("items").EnumerateArray().ShouldAllBe(i => FieldsOf(i).SequenceEqual(_itemFields));
        foreach (var key in new[]
                 {
                     empty.Slug, draft.Slug, draft.Id.ToString(), dropped.Slug, archived.Slug, archived.Id.ToString(),
                     Guid.CreateVersion7().ToString(), "Not-A-Slug", "x",
                 })
        {
            (await PublicAsync($"{_competitions}/{key}")).ShouldBeProblem(StatusCodes.Status404NotFound, "COMPETITION_NOT_FOUND");
        }

        Ids((await App.Server.GetAsync(_competitions, _elsscHost)).Json).ShouldBeEmpty();
        (await App.Server.GetAsync($"{_competitions}/{league.Id}", _elsscHost)).ShouldBeProblem(StatusCodes.Status404NotFound, "COMPETITION_NOT_FOUND");
        (await App.Server.GetAsync($"{_competitions}/{league.Slug}", _elsscHost)).ShouldBeProblem(StatusCodes.Status404NotFound, "COMPETITION_NOT_FOUND");
    }

    // A direct edition goes from draft straight to in progress, so it was public before it was cancelled.
    [Fact]
    public async Task A_quick_match_stays_public_when_its_edition_is_cancelled()
    {
        var (kmsa, owner) = await PublicTenantAsync("kmsa");
        await TenantTestData.EnableSportAsync(App.Services, kmsa, Football, Ct);
        var friendlies = await SaveCompetitionAsync(App.Services, kmsa, "Friendlies", Football);
        var home = await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Ntinda Swifts FC", Football);
        var away = await TeamRequests.SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC", Football);
        using var created = await owner.PostAsJsonAsync(
            $"{EditionsPath(friendlies.Id)}/single-contest",
            new { date = "2027-02-06", homeTeamId = home.Id, awayTeamId = away.Id, template = new { code = "FOOTBALL_CUP" } },
            Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var match = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (await StatusAsync()).ShouldBe("IN_PROGRESS");

        await CancelEditionAsync(owner, friendlies.Id, match.GetProperty("id").GetGuid(), "The ground flooded");

        (await StatusAsync()).ShouldBe("CANCELLED");

        async Task<string?> StatusAsync() => (await PublicAsync($"{_competitions}/{friendlies.Slug}")).Json.GetProperty("editions")
            .EnumerateArray().ShouldHaveSingleItem().GetProperty("status").GetString();
    }

    [Fact]
    public async Task The_list_is_sorted_by_name_paged_and_filtered_by_sport()
    {
        var (kmsa, _) = await PublicTenantAsync("kmsa");
        var shield = await SavePublicCompetitionAsync(kmsa, "Metro Charity Shield");
        var cup = await SavePublicCompetitionAsync(kmsa, "metro cup", TestballShort);
        var league = await SavePublicCompetitionAsync(kmsa, "Metro Football League");

        var first = (await PublicAsync($"{_competitions}?limit=2")).Json;
        var cursor = first.GetProperty("page").GetProperty("nextCursor").GetString().ShouldNotBeNull();
        var second = (await PublicAsync($"{_competitions}?limit=2&cursor={Uri.EscapeDataString(cursor)}")).Json;

        Ids(first).ShouldBe([shield.Id, cup.Id]);
        first.GetProperty("page").GetProperty("hasMore").GetBoolean().ShouldBeTrue();
        Ids(second).ShouldBe([league.Id]);
        (second.GetProperty("page").GetProperty("hasMore").GetBoolean(), second.GetProperty("page").GetProperty("nextCursor").ValueKind)
            .ShouldBe((false, JsonValueKind.Null));
        Ids((await PublicAsync($"{_competitions}?variant={TestballShort}")).Json).ShouldBe([cup.Id]);
        foreach (var query in new[] { "limit=0", "limit=101", "limit=ten", "cursor=nonsense", "variant=a%00b" })
        {
            (await PublicAsync($"{_competitions}?{query}")).ShouldBeProblem(StatusCodes.Status400BadRequest, "VALIDATION_INVALID_QUERY");
        }
    }

    [Fact]
    public async Task The_logo_is_linked_by_its_public_paths()
    {
        var (kmsa, owner) = await PublicTenantAsync("kmsa");
        var league = await SavePublicCompetitionAsync(kmsa, "Metro Football League");
        await OkAsync(await owner.PutAsync(CompetitionLogoPath(league.Id), Form(TestImages.TransparentPng(800, 400)), Ct));

        var logo = (await PublicAsync($"{_competitions}/{league.Slug}")).Json.GetProperty("logo");

        (await PublicAsync(_competitions)).Json.GetProperty("items")[0].GetProperty("logo").GetRawText().ShouldBe(logo.GetRawText());
        FieldsOf(logo).ShouldBe(["thumbnailUrl", "mediumUrl"]);
        foreach (var path in logo.EnumerateObject().Select(p => p.Value.GetString()!))
        {
            path.ShouldStartWith("/api/public/v1/assets/");
            (await PublicAsync(path)).Status.ShouldBe(StatusCodes.Status200OK, path);
        }
    }

    [Fact]
    public async Task A_site_that_is_not_public_shows_nothing()
    {
        var (kmsa, _) = await PublicTenantAsync("kmsa", publicEnabled: false);
        var league = await SavePublicCompetitionAsync(kmsa, "Metro Football League");

        foreach (var path in new[] { _competitions, $"{_competitions}/{league.Id}" })
        {
            (await PublicAsync(path)).ShouldBeProblem(StatusCodes.Status403Forbidden, "TENANT_UNAVAILABLE");
        }
    }

    private static string[] FieldsOf(JsonElement element) => [.. element.EnumerateObject().Select(property => property.Name)];

    private static Guid[] Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private Task<PublicResponse> PublicAsync(string pathAndQuery, params (string Name, string Value)[] headers) =>
        App.Server.GetAsync(pathAndQuery, _kmsaHost, headers: headers);

    private async Task<Competition> SavePublicCompetitionAsync(
        Guid tenant, string name, string variant = TestballFull)
    {
        var competition = await SaveCompetitionAsync(App.Services, tenant, name, variant);
        await SaveEditionAsync(App.Services, tenant, competition.Id, "2027", EditionStatus.RegistrationOpen);
        return competition;
    }

    private async Task<(Guid Tenant, HttpClient Owner)> PublicTenantAsync(string slug, bool publicEnabled = true)
    {
        App.Authorization.UseIdentityRoles();
        var tenant = await TenantTestData.SaveTenantAsync(App.Services, slug, TenantStatus.Active, publicEnabled, withDomain: true, Ct);
        await TenantTestData.EnableSportAsync(App.Services, tenant, TestballFull, Ct);
        var member = await CreateMemberAsync(
            App.Services, tenant, MailboxOf(IdentityRoles.TenantOwner, $"{slug}.example"), Ct, TenantWide(IdentityRoles.TenantOwner));
        return (tenant, App.ClientFor(member.UserId, tenant));
    }
}
