using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Creating an edition (S09-T2b; D3, D5): the fields, the rules resolved as the preview resolves them and stored with
/// their pinned versions, the template's sport, the resolver's problems on their fields under <c>rules.</c>, the dates,
/// the label, the slug, the competition's status, the body's shape, the audit and the roles.
/// </summary>
public sealed class CreateEditionTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    // T2 acceptance 1: FOOTBALL_LEAGUE with a changed bench size; the stored snapshot is the preview's (hash compared).
    [Fact]
    public async Task An_edition_is_created_with_a_changed_bench_size_and_stores_the_preview_s_snapshot()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        body["label"] = " 2027 ";
        body["registrationOpensOn"] = "2026-11-01";
        body["registrationClosesOn"] = "2027-01-15";
        body["entryMode"] = "REGISTRATION";

        using var response = await owner.PostAsJsonAsync(EditionsPath(league), body, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var edition = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var id = IdOf(edition);
        response.Headers.Location!.ToString().ShouldBe(EditionPath(league, id));
        response.Headers.ETag!.Tag.ShouldBe($"\"{edition.GetProperty("version").GetUInt32()}\"");
        edition.EnumerateObject().Select(p => p.Name).ShouldBe(
        [
            "id", "competitionId", "label", "slug", "startDate", "endDate", "registrationOpensOn", "registrationClosesOn",
            "entryMode", "status", "rules", "registrations", "rosters", "structure", "version",
        ]);
        (edition.GetProperty("structure").GetProperty("status").GetString(), edition.GetProperty("structure").GetProperty("stale").GetBoolean())
            .ShouldBe(("NONE", false));
        (edition.GetProperty("competitionId").GetGuid(), edition.GetProperty("label").GetString(), edition.GetProperty("slug").GetString())
            .ShouldBe((league, "2027", "2027"));
        (edition.GetProperty("startDate").GetString(), edition.GetProperty("endDate").GetString(),
                edition.GetProperty("registrationOpensOn").GetString(), edition.GetProperty("registrationClosesOn").GetString())
            .ShouldBe(("2027-02-06", "2027-11-27", "2026-11-01", "2027-01-15"));
        (edition.GetProperty("entryMode").GetString(), edition.GetProperty("status").GetString()).ShouldBe(("REGISTRATION", "DRAFT"));

        // The versions the resolver used are pinned; the request's values come back as sent.
        var rules = edition.GetProperty("rules");
        rules.GetProperty("template").GetRawText().ShouldBe("""{"code":"FOOTBALL_LEAGUE","version":2}""");
        rules.GetProperty("format").GetRawText().ShouldBe("""{"code":"ROUND_ROBIN","version":1,"parameters":{"cycles":2}}""");
        rules.GetProperty("overrides").GetRawText().ShouldBe("""{"lineup.bench_max":7}""");

        using var preview = await owner.PostAsJsonAsync(PreviewPath("FOOTBALL_LEAGUE"), PreviewBodyOf(LeagueRules()), Ct);
        preview.StatusCode.ShouldBe(HttpStatusCode.OK, await preview.Content.ReadAsStringAsync(Ct));
        var snapshot = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);
        snapshot.GetProperty("values").GetProperty("lineup").GetProperty("benchMax").GetInt32().ShouldBe(7);
        rules.GetProperty("hash").GetString().ShouldBe(snapshot.GetProperty("hash").GetString());

        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        var saved = await context.Set<Edition>().AsNoTracking().Include(e => e.StatusHistory).SingleAsync(Ct);
        (saved.TenantId, saved.LabelKey, saved.RulesHash).ShouldBe((kmsa, "2027", rules.GetProperty("hash").GetString()));
        Hash(saved.RulesCanonicalJson).ShouldBe(saved.RulesHash);
        var created = saved.StatusHistory.ShouldHaveSingleItem();
        (created.FromStatus, created.ToStatus, created.Reason).ShouldBe((null, EditionStatus.Draft, null));
        (await owner.ReadJsonAsync(EditionPath(league, id), Ct)).GetRawText().ShouldBe(edition.GetRawText());

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.create");
        (entry.EntityType, entry.EntityId, entry.Outcome).ShouldBe(("Edition", id, AuditOutcome.Success));
    }

    // D5: a template version asked for is the one used; a later version never changes the draft.
    [Fact]
    public async Task A_template_version_asked_for_is_kept()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        body["rules"] = LeagueRules(templateVersion: 1);

        var edition = await CreateEditionAsync(owner, league, body);

        edition.GetProperty("rules").GetProperty("template").GetProperty("version").GetInt32().ShouldBe(1);
        using var preview = await owner.PostAsJsonAsync(PreviewPath("FOOTBALL_LEAGUE") + "?version=1", PreviewBodyOf(LeagueRules()), Ct);
        var snapshot = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);
        edition.GetProperty("rules").GetProperty("hash").GetString().ShouldBe(snapshot.GetProperty("hash").GetString());
    }

    // D5: the template must be for the competition's sport; an unknown code or version is said on its field.
    [Fact]
    public async Task A_template_of_another_sport_or_one_that_does_not_exist_is_refused_on_its_field()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var testball = IdOf(await CreateCompetitionAsync(owner, MetroFootballLeague()));
        var league = await LeagueAsync(owner);
        var unknownCode = Edition2027();
        ((Dictionary<string, object?>)unknownCode["rules"]!)["template"] = new Dictionary<string, object?> { ["code"] = "FOOTBALL_FESTIVAL" };
        var unknownVersion = Edition2027();
        unknownVersion["rules"] = LeagueRules(templateVersion: 9);

        using var otherSport = await owner.PostAsJsonAsync(EditionsPath(testball), Edition2027(), Ct);
        using var noCode = await owner.PostAsJsonAsync(EditionsPath(league), unknownCode, Ct);
        using var noVersion = await owner.PostAsJsonAsync(EditionsPath(league), unknownVersion, Ct);

        FieldsOf(await otherSport.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "EDITION_TEMPLATE_VARIANT_MISMATCH"))
            .ShouldBe(["rules.template.code"]);
        FieldsOf(await noCode.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "EDITION_TEMPLATE_NOT_FOUND"))
            .ShouldBe(["rules.template.code"]);
        FieldsOf(await noVersion.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "EDITION_TEMPLATE_NOT_FOUND"))
            .ShouldBe(["rules.template.version"]);
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Edition>().CountAsync(Ct)).ShouldBe(0);
    }

    // D5: every resolver problem is a 422 on its field under rules., as the preview answers.
    [Fact]
    public async Task The_resolver_s_problems_are_answered_on_their_fields_under_rules()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        var rules = LeagueRules(benchMax: 40);
        ((Dictionary<string, object?>)rules["overrides"]!)["standings.points.draw"] = 2;
        ((Dictionary<string, object?>)rules["overrides"]!)["substitutions.max"] = 1.5;
        ((Dictionary<string, object?>)rules["format"]!)["parameters"] = new Dictionary<string, object?> { ["cycles"] = 9 };
        body["rules"] = rules;

        using var response = await owner.PostAsJsonAsync(EditionsPath(league), body, Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "FORMAT_PARAMETER_INVALID");
        problem.GetProperty("errors").EnumerateArray()
            .Select(e => (e.GetProperty("field").GetString(), e.GetProperty("code").GetString()))
            .ShouldBe(
            [
                ("rules.format.parameters.cycles", "FORMAT_PARAMETER_INVALID"),
                ("rules.overrides.lineup.bench_max", "RULESET_PARAMETER_OUT_OF_RANGE"),
                ("rules.overrides.standings.points.draw", "RULESET_PARAMETER_UNKNOWN"),
                ("rules.overrides.substitutions.max", "RULESET_PARAMETER_OUT_OF_RANGE"),
            ]);
    }

    // D3: the end on or after the start; registration days on or before the end, opening on or before closing.
    [Theory]
    [InlineData("2027-02-05", null, null, "endDate")]
    [InlineData("2027-11-27", "2027-11-28", null, "registrationOpensOn")]
    [InlineData("2027-11-27", null, "2027-11-28", "registrationClosesOn")]
    [InlineData("2027-11-27", "2027-01-15", "2027-01-14", "registrationClosesOn")]
    public async Task Dates_that_do_not_fit_together_are_refused_on_their_field(
        string endDate, string? opensOn, string? closesOn, string field)
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        body["endDate"] = endDate;
        body["registrationOpensOn"] = opensOn;
        body["registrationClosesOn"] = closesOn;

        using var response = await owner.PostAsJsonAsync(EditionsPath(league), body, Ct);

        FieldsOf(await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "EDITION_DATES_INVALID")).ShouldBe([field]);
    }

    // D3: registration may open and close before the edition starts, and on its last day; a one-day edition is fine.
    [Fact]
    public async Task Registration_days_before_the_start_and_a_one_day_edition_are_accepted()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027("Festival day");
        body["startDate"] = "2027-06-12";
        body["endDate"] = "2027-06-12";
        body["registrationOpensOn"] = "2027-05-01";
        body["registrationClosesOn"] = "2027-06-12";

        var edition = await CreateEditionAsync(owner, league, body);

        edition.GetProperty("slug").GetString().ShouldBe("festival-day");
    }

    // D3: a label is unique per competition among editions that aren't cancelled, ignoring case and spaces; the slug never repeats.
    [Fact]
    public async Task A_second_edition_with_the_same_label_is_refused_and_slugs_never_repeat()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var first = await CreateEditionAsync(owner, league, Edition2027("Season 2027"));

        using var taken = await owner.PostAsJsonAsync(EditionsPath(league), Edition2027("  season   2027 "), Ct);
        var otherCompetition = await CreateEditionAsync(owner, cup, Edition2027("Season 2027"));
        var sameSlug = await CreateEditionAsync(owner, league, Edition2027("Season 2027!"));

        var problem = await taken.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_LABEL_TAKEN");
        FieldsOf(problem).ShouldBe(["label"]);
        var heldBy = problem.GetProperty("heldBy");
        (heldBy.GetProperty("id").GetGuid(), heldBy.GetProperty("label").GetString()).ShouldBe((IdOf(first), "Season 2027"));
        otherCompetition.GetProperty("slug").GetString().ShouldBe("season-2027");
        sameSlug.GetProperty("slug").GetString().ShouldBe("season-2027-2");

        // A cancelled edition's label is free again; its slug stays its own (D3).
        await CancelEditionAsync(owner, league, IdOf(first), "Season moved to 2028");
        var again = await CreateEditionAsync(owner, league, Edition2027("Season 2027"));
        again.GetProperty("slug").GetString().ShouldBe("season-2027-3");
        await using var scope = ScopeFor(App.Services, kmsa, out var context);
        (await context.Set<Edition>().CountAsync(e => e.CompetitionId == league, Ct)).ShouldBe(3);
    }

    // T2 acceptance 5: a new edition of an inactive or archived competition.
    [Theory]
    [InlineData(CompetitionStatus.Inactive)]
    [InlineData(CompetitionStatus.Archived)]
    public async Task An_edition_of_an_inactive_or_archived_competition_is_refused(CompetitionStatus status)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Women's League", Football, status);

        using var response = await owner.PostAsJsonAsync(EditionsPath(competition.Id), Edition2027(), Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_UNAVAILABLE");
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.create").ErrorCode
            .ShouldBe("COMPETITION_UNAVAILABLE");
    }

    [Fact]
    public async Task An_unknown_or_another_tenant_s_competition_is_not_found()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var (_, elsscOwner) = await FootballTenantAsync("elssc", IdentityRoles.TenantOwner);
        var festival = await LeagueAsync(elsscOwner, "Inter-Schools Football Festival");

        foreach (var competitionId in new[] { Guid.CreateVersion7(), festival })
        {
            using var response = await owner.PostAsJsonAsync(EditionsPath(competitionId), Edition2027(), Ct);
            await response.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        }
    }

    [Theory]
    [InlineData("label", null)]
    [InlineData("label", "   ")]
    [InlineData("label", 51)]
    [InlineData("startDate", null)]
    [InlineData("endDate", null)]
    [InlineData("entryMode", null)]
    [InlineData("rules", null)]
    public async Task The_shape_is_checked_on_each_field(string field, object? value)
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var body = Edition2027();
        body[field] = value is int length ? new string('7', length) : value;

        using var response = await owner.PostAsJsonAsync(EditionsPath(league), body, Ct);

        FieldsOf(await response.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST")).ShouldContain(field);
    }

    [Fact]
    public async Task Missing_rules_parts_a_wrong_value_and_unknown_members_are_named()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var noFormat = Edition2027();
        noFormat["rules"] = new Dictionary<string, object?> { ["template"] = new Dictionary<string, object?> { ["code"] = "FOOTBALL_LEAGUE", ["version"] = 0 } };
        var wrongMode = Edition2027();
        wrongMode["entryMode"] = "INVITATION";
        var withStatus = Edition2027();
        withStatus["status"] = "REGISTRATION_OPEN";

        using var format = await owner.PostAsJsonAsync(EditionsPath(league), noFormat, Ct);
        using var mode = await owner.PostAsJsonAsync(EditionsPath(league), wrongMode, Ct);
        using var status = await owner.PostAsJsonAsync(EditionsPath(league), withStatus, Ct);

        FieldsOf(await format.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe(["rules.template.version", "rules.format"], ignoreOrder: true);
        FieldsOf(await mode.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST")).ShouldBe(["entryMode"]);
        FieldsOf(await status.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST")).ShouldBe(["status"]);
    }

    // D14: adding an edition is the tenant's administrators' and the competition manager's (the owner's, above).
    [Theory]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.ResultsOfficer, false)]
    [InlineData(IdentityRoles.DataEntry, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    [InlineData(IdentityRoles.Scorer, false)]
    public async Task Only_those_who_manage_competitions_may_add_editions(string role, bool allowed)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var client = await MemberAsync(kmsa, "kmsa", role);

        using var response = await client.PostAsJsonAsync(EditionsPath(league), Edition2027(), Ct);

        if (allowed)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        else
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    private static string Hash(string canonicalJson) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson)));
}
