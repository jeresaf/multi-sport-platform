using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>Requests to <c>/api/admin/v1/competitions/{competitionId}/editions</c> (S09 D3, D5) and editions saved directly.</summary>
internal static class EditionRequests
{
    /// <summary>The seeded football variant the football ruleset templates are written for.</summary>
    public const string Football = "FOOTBALL_ASSOCIATION";

    public static string EditionsPath(Guid competitionId) => $"{CompetitionPath(competitionId)}/editions";

    public static string EditionPath(Guid competitionId, Guid editionId) => $"{EditionsPath(competitionId)}/{editionId}";

    public static string EditionRulesPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/rules";

    public static string AmendmentsPath(Guid competitionId, Guid editionId) => $"{EditionRulesPath(competitionId, editionId)}/amendments";

    public static string OpenRegistrationPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/registration/open";

    public static string CloseRegistrationPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/registration/close";

    public static string CancelPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/cancel";

    public static string PreviewPath(string templateCode) => $"/api/admin/v1/ruleset-templates/{templateCode}/preview";

    /// <summary>The rules of the pilot customer's league (pilot-customer.md): a double round robin with a smaller bench.</summary>
    public static Dictionary<string, object?> LeagueRules(int benchMax = 7, int? templateVersion = null) => new()
    {
        ["template"] = templateVersion is { } version
            ? new Dictionary<string, object?> { ["code"] = "FOOTBALL_LEAGUE", ["version"] = version }
            : new Dictionary<string, object?> { ["code"] = "FOOTBALL_LEAGUE" },
        ["format"] = new Dictionary<string, object?> { ["code"] = "ROUND_ROBIN", ["parameters"] = new Dictionary<string, object?> { ["cycles"] = 2 } },
        ["overrides"] = new Dictionary<string, object?> { ["lineup.bench_max"] = benchMax },
    };

    /// <summary>Metro Football League's 2027 edition (D23's dates), entered directly.</summary>
    public static Dictionary<string, object?> Edition2027(string label = "2027") => new()
    {
        ["label"] = label,
        ["startDate"] = "2027-02-06",
        ["endDate"] = "2027-11-27",
        ["entryMode"] = "DIRECT",
        ["rules"] = LeagueRules(),
    };

    /// <summary>The preview's body for <paramref name="rules"/>: the same format and overrides, without the template.</summary>
    public static Dictionary<string, object?> PreviewBodyOf(Dictionary<string, object?> rules) => new()
    {
        ["format"] = rules["format"],
        ["overrides"] = rules["overrides"],
    };

    /// <summary>Creates an edition over HTTP and answers it.</summary>
    public static async Task<JsonElement> CreateEditionAsync(HttpClient client, Guid competitionId, Dictionary<string, object?> body)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(EditionsPath(competitionId), body, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Cancels an edition over HTTP (S09 D4) and answers it.</summary>
    public static Task<JsonElement> CancelEditionAsync(HttpClient client, Guid competitionId, Guid editionId, string reason) =>
        PostOkAsync(client, CancelPath(competitionId, editionId), new Dictionary<string, object?> { ["reason"] = reason });

    /// <summary>Opens registration over HTTP (S09 D4) and answers the edition.</summary>
    public static Task<JsonElement> OpenRegistrationAsync(HttpClient client, Guid competitionId, Guid editionId) =>
        PostOkAsync(client, OpenRegistrationPath(competitionId, editionId), new Dictionary<string, object?>());

    /// <summary>Amends the rules over HTTP (S09 D7) and answers the edition.</summary>
    public static Task<JsonElement> AmendRulesAsync(HttpClient client, Guid competitionId, Guid editionId, int benchMax, string reason) =>
        PostOkAsync(client, AmendmentsPath(competitionId, editionId), new Dictionary<string, object?>
        {
            ["overrides"] = new Dictionary<string, object?> { ["lineup.bench_max"] = benchMax },
            ["reason"] = reason,
        });

    private static async Task<JsonElement> PostOkAsync(HttpClient client, string path, Dictionary<string, object?> body)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(path, body, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>
    /// An edition saved directly (no request, no resolver) with placeholder rules of <paramref name="formatCode"/>
    /// (version 1), starting on 6 February 2027 unless <paramref name="startDate"/> says otherwise, for counts and reads
    /// that don't look at the rules; a draft unless <paramref name="status"/> says
    /// otherwise (moved through the domain: registration opened, then closed, or cancelled).
    /// </summary>
    public static async Task<Edition> SaveEditionAsync(
        IServiceProvider services,
        Guid tenantId,
        Guid competitionId,
        string label,
        EditionStatus status = EditionStatus.Draft,
        string formatCode = "ROUND_ROBIN",
        DateOnly? startDate = null)
    {
        await using var scope = ScopeFor(services, tenantId, out var context);
        var entryMode = status is EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed
            ? EditionEntryMode.Registration
            : EditionEntryMode.Direct;
        var edition = Edition.Create(
            competitionId,
            new EditionDetails(label, startDate ?? new DateOnly(2027, 2, 6), new DateOnly(2027, 11, 27), null, null, entryMode),
            new EditionRules("FOOTBALL_LEAGUE", 2, formatCode, 1, "{}", "{}", """{"format":{}}""", "sha256:" + new string('b', 64)),
            Edition.ProposeSlug(label),
            SystemActor.Instance,
            Now);
        if (status is EditionStatus.RegistrationOpen or EditionStatus.RegistrationClosed)
        {
            edition.OpenRegistration(SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }

        if (status == EditionStatus.RegistrationClosed)
        {
            edition.CloseRegistration(SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }

        if (status == EditionStatus.Cancelled)
        {
            edition.Cancel("Not held this year", SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }

        context.Add(edition);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return edition;
    }

    /// <summary>The fields named in a problem's <c>errors</c>, in order.</summary>
    public static string?[] FieldsOf(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateArray().Select(error => error.GetProperty("field").GetString())];
}
