using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Frozen and amended rules (S09-T2c; D5–D7, D18; T2 acceptance 2): leaving DRAFT freezes version 1; a rules change by
/// update is <c>EDITION_RULES_FROZEN</c> while the details still change; an amendment stores version 2 with its reason,
/// effective from now, and leaves version 1's row as it was; the rules read, the refusals and the roles.
/// </summary>
public sealed class EditionRulesTests(PostgresFixture fixture) : EditionsTest(fixture)
{
    // T2 acceptance 2, with the row's bytes.
    [Fact]
    public async Task Leaving_draft_freezes_version_1_and_an_amendment_stores_version_2_keeping_version_1_unchanged()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        var editionId = IdOf(edition);
        var draftHash = edition.GetProperty("rules").GetProperty("hash").GetString()!;
        var frozenAt = App.Clock.GetUtcNow();
        var opened = await OpenRegistrationAsync(owner, league, editionId);
        var versionOne = await RulesRowsAsync(kmsa, editionId);

        var change = RegistrationEdition();
        change["rules"] = LeagueRules(benchMax: 9);
        using var frozen = await owner.PutAsJsonAsync(EditionPath(league, editionId), change, Ct);
        FieldsOf(await frozen.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_RULES_FROZEN")).ShouldBe(["rules"]);

        App.Clock.Advance(TimeSpan.FromDays(30));
        var amended = await AmendRulesAsync(owner, league, editionId, benchMax: 9, " Board decision, 12 January ");

        var rules = amended.GetProperty("rules");
        rules.GetProperty("currentVersion").GetInt32().ShouldBe(2);
        rules.GetProperty("overrides").GetRawText().ShouldBe("""{"lineup.bench_max":9}""");
        rules.GetProperty("format").GetProperty("parameters").GetRawText()
            .ShouldBe(opened.GetProperty("rules").GetProperty("format").GetProperty("parameters").GetRawText());
        using var preview = await owner.PostAsJsonAsync(PreviewPath("FOOTBALL_LEAGUE"), PreviewBodyOf(LeagueRules(benchMax: 9)), Ct);
        var amendedHash = (await preview.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("hash").GetString()!;
        rules.GetProperty("hash").GetString().ShouldBe(amendedHash);

        // Version 1's row, every column as text, is what it was when the rules froze.
        var rows = await RulesRowsAsync(kmsa, editionId);
        rows.Count.ShouldBe(2);
        rows[0].ShouldBe(versionOne.ShouldHaveSingleItem());

        var read = await owner.ReadJsonAsync(EditionRulesPath(league, editionId), Ct);
        (read.GetProperty("frozen").GetBoolean(), read.GetProperty("currentVersion").GetInt32()).ShouldBe((true, 2));
        read.GetProperty("draft").ValueKind.ShouldBe(JsonValueKind.Null);
        var versions = read.GetProperty("versions").EnumerateArray().ToList();
        versions.Select(v => v.GetProperty("version").GetInt32()).ShouldBe([2, 1]);
        versions.Select(v => v.GetProperty("hash").GetString()).ShouldBe([amendedHash, draftHash]);
        versions.Select(v => v.GetProperty("snapshot").GetProperty("hash").GetString()).ShouldBe([amendedHash, draftHash]);
        versions.Select(v => v.GetProperty("reason").GetString()).ShouldBe(["Board decision, 12 January", null]);
        versions.Select(v => v.GetProperty("effectiveFrom").GetDateTimeOffset()).ShouldBe([frozenAt.AddDays(30), frozenAt]);
        versions.Select(v => v.GetProperty("snapshot").GetProperty("values").GetProperty("lineup").GetProperty("benchMax").GetInt32())
            .ShouldBe([9, 7]);

        var events = await RulesEventsAsync(kmsa);
        events.Select(m => m.EventName).ShouldBe(["EditionRulesFrozen", "EditionRulesAmended"]);
        JsonSerializer.Deserialize<EditionRulesAmended.V1>(events[1].Payload, MessageSerialization.Options)
            .ShouldBe(new EditionRulesAmended.V1(kmsa, league, editionId, 2, 1, amendedHash, frozenAt.AddDays(30)));

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "edition.rules.amend");
        (entry.EntityId, entry.Reason, entry.Outcome).ShouldBe((editionId, "Board decision, 12 January", AuditOutcome.Success));
    }

    [Fact]
    public async Task A_draft_s_rules_read_as_the_preview_s_snapshot_without_versions()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, Edition2027());
        using var preview = await owner.PostAsJsonAsync(PreviewPath("FOOTBALL_LEAGUE"), PreviewBodyOf(LeagueRules()), Ct);
        var snapshot = await preview.Content.ReadFromJsonAsync<JsonElement>(Ct);

        var read = await owner.ReadJsonAsync(EditionRulesPath(league, IdOf(edition)), Ct);

        (read.GetProperty("frozen").GetBoolean(), read.GetProperty("currentVersion").ValueKind).ShouldBe((false, JsonValueKind.Null));
        read.GetProperty("versions").GetArrayLength().ShouldBe(0);
        // The same snapshot; maps keyed by codes may list their keys in another order.
        JsonElement.DeepEquals(read.GetProperty("draft"), snapshot).ShouldBeTrue();
    }

    // Owner, S09-T2c plan (C): once frozen the details still change; the rules and the entry mode don't.
    [Fact]
    public async Task A_frozen_edition_s_details_change_but_not_its_entry_mode_and_a_cancelled_edition_takes_nothing()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        await OpenRegistrationAsync(owner, league, IdOf(edition));
        var details = RegistrationEdition("2027 season");
        details["endDate"] = "2027-12-04";
        var direct = RegistrationEdition();
        direct["entryMode"] = "DIRECT";

        using var changed = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), details, Ct);
        using var entryMode = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), direct, Ct);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));
        var updated = await changed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        (updated.GetProperty("label").GetString(), updated.GetProperty("endDate").GetString()).ShouldBe(("2027 season", "2027-12-04"));
        updated.GetProperty("rules").GetProperty("currentVersion").GetInt32().ShouldBe(1);
        FieldsOf(await entryMode.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID")).ShouldBe(["entryMode"]);

        await CancelEditionAsync(owner, league, IdOf(edition), "Season moved to 2028");
        using var cancelled = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), RegistrationEdition("2027 again"), Ct);
        await cancelled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");

        // The status is refused before the label: another edition's label still answers EDITION_STATUS_INVALID.
        await CreateEditionAsync(owner, league, RegistrationEdition("2028 season"));
        using var takenLabel = await owner.PutAsJsonAsync(EditionPath(league, IdOf(edition)), RegistrationEdition("2028 season"), Ct);
        await takenLabel.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
    }

    [Fact]
    public async Task An_amendment_is_refused_on_a_draft_or_a_cancelled_edition_or_when_nothing_changes()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var draft = await CreateEditionAsync(owner, league, RegistrationEdition());
        var cancelled = await CreateEditionAsync(owner, league, Edition2027("2028"));
        await CancelEditionAsync(owner, league, IdOf(cancelled), "Not held");

        using var onDraft = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(draft)), Amendment(9), Ct);
        using var onCancelled = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(cancelled)), Amendment(9), Ct);
        await OpenRegistrationAsync(owner, league, IdOf(draft));
        using var unchanged = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(draft)), Amendment(7), Ct);

        await onDraft.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        await onCancelled.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_STATUS_INVALID");
        FieldsOf(await unchanged.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "EDITION_RULES_UNCHANGED")).ShouldBe(["overrides"]);
    }

    // Two moves out of one draft at once both add version 1: the later one is a conflict, never a 500. When they
    // don't overlap, the later one finds the edition open (EDITION_STATUS_INVALID); either way one version is stored.
    [Fact]
    public async Task Two_moves_out_of_one_draft_at_once_freeze_one_version()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        // Several drafts, a pair of moves on each, all at once: at least some pairs overlap.
        List<Guid> drafts = [];
        foreach (var label in new[] { "2027", "2028", "2029", "2030", "2031" })
        {
            drafts.Add(IdOf(await CreateEditionAsync(owner, league, RegistrationEdition(label))));
        }

        var pairs = await Task.WhenAll(drafts.Select(id => Task.WhenAll(
            owner.PostAsync(OpenRegistrationPath(league, id), null, Ct),
            owner.PostAsync(OpenRegistrationPath(league, id), null, Ct))));

        foreach (var (responses, id) in pairs.Zip(drafts))
        {
            await ShouldBeOneSuccessAndOneOfAsync(responses, HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT", "EDITION_STATUS_INVALID");
            (await RulesRowsAsync(kmsa, id)).ShouldHaveSingleItem();
        }

        (await RulesEventsAsync(kmsa)).Count(m => m.EventName == "EditionRulesFrozen").ShouldBe(drafts.Count);
    }

    // Two amendments at once both add version 2: the later one is a conflict. When they don't overlap, the later
    // one changes nothing (EDITION_RULES_UNCHANGED); either way one amendment is stored.
    [Fact]
    public async Task Two_amendments_at_once_store_one_version()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        await OpenRegistrationAsync(owner, league, IdOf(edition));

        var responses = await Task.WhenAll(
            owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), Amendment(9), Ct),
            owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), Amendment(9), Ct));

        var refused = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
        var code = refused.StatusCode == HttpStatusCode.Conflict ? "EDITION_CONCURRENCY_CONFLICT" : "EDITION_RULES_UNCHANGED";
        await ShouldBeOneSuccessAndOneOfAsync(responses, refused.StatusCode, code);
        (await RulesRowsAsync(kmsa, IdOf(edition))).Count.ShouldBe(2);
        (await RulesEventsAsync(kmsa)).Select(m => m.EventName).ShouldBe(["EditionRulesFrozen", "EditionRulesAmended"]);
    }

    [Fact]
    public async Task An_archived_competition_s_edition_takes_no_amendment()
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        await OpenRegistrationAsync(owner, league, IdOf(edition));
        await MoveCompetitionAsync(owner, league, "ARCHIVED", "No season this year");

        using var archived = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), Amendment(9), Ct);

        await archived.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        (await RulesRowsAsync(kmsa, IdOf(edition))).ShouldHaveSingleItem();
    }

    // D7: only the overrides and the reason; resolver problems on their field under overrides.
    [Fact]
    public async Task An_amendment_takes_only_overrides_and_a_reason_and_answers_rule_problems_on_their_field()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        await OpenRegistrationAsync(owner, league, IdOf(edition));
        var path = AmendmentsPath(league, IdOf(edition));
        var withFormat = Amendment(9);
        withFormat["format"] = new Dictionary<string, object?> { ["code"] = "ROUND_ROBIN" };
        var noReason = Amendment(9);
        noReason["reason"] = " ";
        var noOverrides = Amendment(9);
        noOverrides.Remove("overrides");

        using var format = await owner.PostAsJsonAsync(path, withFormat, Ct);
        using var reason = await owner.PostAsJsonAsync(path, noReason, Ct);
        using var overrides = await owner.PostAsJsonAsync(path, noOverrides, Ct);
        using var outOfRange = await owner.PostAsJsonAsync(path, Amendment(16), Ct);

        format.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var reasonProblem = await reason.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        reasonProblem.GetProperty("errors").EnumerateArray().Single().GetProperty("code").GetString().ShouldBe("VALIDATION_REASON_REQUIRED");
        await overrides.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
        FieldsOf(await outOfRange.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "RULESET_PARAMETER_OUT_OF_RANGE"))
            .ShouldBe(["overrides.lineup.bench_max"]);
        (await owner.ReadJsonAsync(EditionRulesPath(league, IdOf(edition)), Ct)).GetProperty("versions").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_another_competition_s_edition_is_not_found()
    {
        var (_, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var cup = await LeagueAsync(owner, "Metro Under-17 Cup");
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        var opened = await OpenRegistrationAsync(owner, league, IdOf(edition));
        var stale = Amendment(9);
        stale["version"] = edition.GetProperty("version").GetUInt32();

        using var conflict = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), stale, Ct);
        using var amendOther = await owner.PostAsJsonAsync(AmendmentsPath(cup, IdOf(edition)), Amendment(9), Ct);
        using var readOther = await owner.GetAsync(EditionRulesPath(cup, IdOf(edition)), Ct);

        await conflict.ShouldBeProblemAsync(HttpStatusCode.Conflict, "EDITION_CONCURRENCY_CONFLICT");
        await amendOther.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        await readOther.ShouldBeProblemAsync(HttpStatusCode.NotFound, "EDITION_NOT_FOUND");
        stale["version"] = opened.GetProperty("version").GetUInt32();
        using var current = await owner.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), stale, Ct);
        current.StatusCode.ShouldBe(HttpStatusCode.OK, await current.Content.ReadAsStringAsync(Ct));
    }

    // D14: every reader reads the rules; the tenant's administrators and the competition manager amend them.
    [Theory]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Roles_read_and_amend_rules_as_granted(string role, bool amends)
    {
        var (kmsa, owner) = await FootballTenantAsync("kmsa", IdentityRoles.TenantOwner);
        var league = await LeagueAsync(owner);
        var edition = await CreateEditionAsync(owner, league, RegistrationEdition());
        await OpenRegistrationAsync(owner, league, IdOf(edition));
        var client = await MemberAsync(kmsa, "kmsa", role);

        using var read = await client.GetAsync(EditionRulesPath(league, IdOf(edition)), Ct);
        using var amend = await client.PostAsJsonAsync(AmendmentsPath(league, IdOf(edition)), Amendment(9), Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        if (amends)
        {
            amend.StatusCode.ShouldBe(HttpStatusCode.OK, await amend.Content.ReadAsStringAsync(Ct));
        }
        else
        {
            await amend.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    private static async Task ShouldBeOneSuccessAndOneOfAsync(HttpResponseMessage[] responses, HttpStatusCode status, params string[] codes)
    {
        try
        {
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1, string.Join(", ", responses.Select(r => r.StatusCode)));
            var refused = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            refused.StatusCode.ShouldBe(status, await refused.Content.ReadAsStringAsync(Ct));
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            problem.GetProperty("code").GetString().ShouldBeOneOf(codes);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private static Dictionary<string, object?> Amendment(int benchMax) => new()
    {
        ["overrides"] = new Dictionary<string, object?> { ["lineup.bench_max"] = benchMax },
        ["reason"] = "Board decision, 12 January",
    };

    /// <summary>Every column of the edition's rules rows as text, by version (read as <c>sp_platform</c>, across tenants).</summary>
    private Task<List<string>> RulesRowsAsync(Guid tenantId, Guid editionId) => QueryAsync(
        DatabaseRoles.Platform,
        $"SELECT r::text FROM competition.edition_rules r WHERE r.tenant_id = '{tenantId}' AND r.edition_id = '{editionId}' " +
        "ORDER BY r.version",
        reader => reader.GetString(0));
}
