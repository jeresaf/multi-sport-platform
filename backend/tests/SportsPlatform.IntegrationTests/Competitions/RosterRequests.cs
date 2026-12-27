using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;
using static SportsPlatform.IntegrationTests.Competitions.RegistrationRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>Requests to rosters through both doors (S09 D9, D10, D15) and the memberships they are built from.</summary>
internal static class RosterRequests
{
    public static string RostersPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/rosters";

    public static string RosterPath(Guid competitionId, Guid editionId, Guid rosterId) => $"{RostersPath(competitionId, editionId)}/{rosterId}";

    public static string TeamRosterPath(Guid teamId, Guid rosterId) => $"{TeamPath(teamId)}/rosters/{rosterId}";

    /// <summary>The roster's ID through the competition's list, by its registration.</summary>
    public static async Task<Guid> RosterIdAsync(HttpClient client, Guid competitionId, Guid editionId, Guid registrationId)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync(RostersPath(competitionId, editionId), ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        var list = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        return list.GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("registrationId").GetGuid() == registrationId)
            .GetProperty("id").GetGuid();
    }

    /// <summary>Adds a person to the roster at <paramref name="rosterPath"/> (200 expected) and answers the roster.</summary>
    public static async Task<JsonElement> AddEntryAsync(HttpClient client, string rosterPath, object body)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync($"{rosterPath}/entries", body, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>
    /// The test's starting point: rosters of one player. <c>roster.min</c> can't go below 11 through the rules, so the
    /// stored snapshot is changed directly (as <c>RosterLifecycleTests</c> does for <c>requires_approval</c>).
    /// </summary>
    public static async Task LowerRosterMinimumAsync(IServiceProvider services, Guid tenantId, Guid editionId)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<CompetitionsDbContext>();
        var changed = await context.Database.ExecuteSqlAsync(
            $$"""
              UPDATE competition.editions
              SET rules_canonical_json = regexp_replace(rules_canonical_json, '("roster":\{[^}]*"min":)[0-9]+', '\1' || '1')
              WHERE id = {{editionId}} AND rules_canonical_json ~ '"roster":\{[^}]*"min":[0-9]+'
              """,
            TestContext.Current.CancellationToken);
        changed.ShouldBe(1);
    }

    /// <summary>The roster's active entry of <paramref name="personId"/>.</summary>
    public static JsonElement EntryOf(JsonElement roster, Guid personId) =>
        roster.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("person").GetProperty("id").GetGuid() == personId);

    /// <summary>
    /// A player membership of <paramref name="personId"/> in <paramref name="teamId"/> saved directly (the test's starting
    /// point), from 10 January 2026 and open unless <paramref name="lastDay"/> ends it.
    /// </summary>
    public static async Task<PlayerMembership> SaveMembershipAsync(
        IServiceProvider services,
        Guid tenantId,
        Guid teamId,
        Guid personId,
        string variant,
        string? shirtNumber,
        string? position,
        DateOnly? lastDay = null)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
        var membership = PlayerMembership.Start(
            teamId, personId, variant, new DateOnly(2026, 1, 10), new PlayerMembershipDetails(position, shirtNumber, IsLoan: false),
            MembershipSource.Manual, SystemActor.Instance, Now.AddDays(-30));
        if (lastDay is { } day)
        {
            membership.End(new MembershipEnding(day, MembershipEndReason.Released, null), SystemActor.Instance, Now.AddDays(-1))
                .IsSuccess.ShouldBeTrue();
        }

        context.Add(membership);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return membership;
    }
}
