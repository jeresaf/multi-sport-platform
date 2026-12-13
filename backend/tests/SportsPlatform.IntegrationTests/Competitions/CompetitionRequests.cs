using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using static SportsPlatform.IntegrationTests.Tenancy.TestSportDefinitions;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>Requests to <c>/api/admin/v1/competitions</c> (S09 D18) and competitions saved directly for the tests.</summary>
internal static class CompetitionRequests
{
    public const string CompetitionsPath = "/api/admin/v1/competitions";

    public static readonly DateTimeOffset Now = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);

    public static string CompetitionPath(Guid competitionId) => $"{CompetitionsPath}/{competitionId}";

    public static string CompetitionStatusPath(Guid competitionId) => $"{CompetitionsPath}/{competitionId}/status";

    public static string CompetitionStatusChangesPath(Guid competitionId) => $"{CompetitionsPath}/{competitionId}/status-changes";

    public static string CompetitionLogoPath(Guid competitionId) => $"{CompetitionsPath}/{competitionId}/logo";

    /// <summary>The pilot customer's league (docs/product/pilot-customer.md) in a test variant, with only the required fields.</summary>
    public static Dictionary<string, object?> MetroFootballLeague() => new()
    {
        ["variant"] = TestballFull,
        ["name"] = "Metro Football League",
    };

    /// <summary>Creates a competition over HTTP and answers it.</summary>
    public static async Task<JsonElement> CreateCompetitionAsync(HttpClient client, Dictionary<string, object?> body)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(CompetitionsPath, body, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Moves a competition over HTTP and answers it.</summary>
    public static async Task<JsonElement> MoveCompetitionAsync(HttpClient client, Guid competitionId, string status, string reason)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(CompetitionStatusPath(competitionId), new { status, reason }, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>A competition saved directly (no request), <c>ACTIVE</c> unless <paramref name="status"/> says otherwise.</summary>
    public static async Task<Competition> SaveCompetitionAsync(
        IServiceProvider services,
        Guid tenantId,
        string name,
        string variant = TestballFull,
        CompetitionStatus status = CompetitionStatus.Active)
    {
        await using var scope = ScopeFor(services, tenantId, out var context);
        var competition = Competition.Create(
            variant, new CompetitionDetails(name, null, null, null), Competition.ProposeSlug(name) + "-" + Guid.NewGuid().ToString("N")[..8],
            SystemActor.Instance, Now);
        if (status == CompetitionStatus.Archived)
        {
            competition.ChangeStatus(CompetitionStatus.Archived, "Not run since the merger", SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }
        else if (status == CompetitionStatus.Inactive)
        {
            competition.ChangeStatus(CompetitionStatus.Inactive, "No season this year", SystemActor.Instance, Now).IsSuccess.ShouldBeTrue();
        }

        context.Add(competition);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return competition;
    }

    public static AsyncServiceScope ScopeFor(IServiceProvider services, Guid tenantId, out CompetitionsDbContext context)
    {
        var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        return scope;
    }
}
