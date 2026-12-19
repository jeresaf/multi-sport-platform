using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// Requests to <c>…/editions/{editionId}/registrations</c> (S09 D8, D18), to the team's door (<c>/teams/{teamId}/…</c>,
/// D15) and registrations saved directly.
/// </summary>
internal static class RegistrationRequests
{
    public static string RegistrationsPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/registrations";

    public static string RegistrationPath(Guid competitionId, Guid editionId, Guid registrationId) =>
        $"{RegistrationsPath(competitionId, editionId)}/{registrationId}";

    public static string DecisionPath(Guid competitionId, Guid editionId, Guid registrationId, string decision) =>
        $"{RegistrationPath(competitionId, editionId, registrationId)}/{decision}";

    public static string TeamPath(Guid teamId) => $"/api/admin/v1/teams/{teamId}";

    public static string TeamRegistrationsPath(Guid teamId) => $"{TeamPath(teamId)}/registrations";

    public static string TeamRegistrationPath(Guid teamId, Guid registrationId, string change) =>
        $"{TeamRegistrationsPath(teamId)}/{registrationId}/{change}";

    public static string OpenEditionsPath(Guid teamId) => $"{TeamPath(teamId)}/open-editions";

    public static string CompetitionEntriesPath(Guid teamId) => $"{TeamPath(teamId)}/competition-entries";

    public static string EntrantCandidatesPath(Guid competitionId, Guid editionId) =>
        $"{EditionPath(competitionId, editionId)}/entrant-candidates";

    /// <summary>Applies for a team through its door over HTTP and answers the registration.</summary>
    public static async Task<JsonElement> ApplyAsync(HttpClient client, Guid teamId, Guid editionId)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(TeamRegistrationsPath(teamId), new { editionId }, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Submits or withdraws a team's registration through its door over HTTP and answers the registration.</summary>
    public static async Task<JsonElement> ChangeAsTeamAsync(HttpClient client, Guid teamId, Guid registrationId, string change)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(TeamRegistrationPath(teamId, registrationId, change), new { }, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Enters a team directly over HTTP and answers the registration.</summary>
    public static async Task<JsonElement> EnterTeamAsync(HttpClient client, Guid competitionId, Guid editionId, Guid teamId)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync(RegistrationsPath(competitionId, editionId), new { teamId }, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>Takes a decision over HTTP (with a reason when given) and answers the registration.</summary>
    public static async Task<JsonElement> DecideAsync(
        HttpClient client, Guid competitionId, Guid editionId, Guid registrationId, string decision, string? reason = null)
    {
        var ct = TestContext.Current.CancellationToken;
        object body = reason is null ? new { } : new { reason };
        using var response = await client.PostAsJsonAsync(DecisionPath(competitionId, editionId, registrationId, decision), body, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    /// <summary>
    /// A team's application saved directly (whatever the edition's status; the team's door checks it): made two minutes before the test clock's
    /// start and submitted a minute later unless told otherwise, so its history rows sort by time before the requests'.
    /// </summary>
    public static async Task<Registration> SaveApplicationAsync(
        IServiceProvider services, Guid tenantId, Guid editionId, Guid teamId, bool submit = true)
    {
        await using var scope = ScopeFor(services, tenantId, out var context);
        var registration = Registration.Apply(editionId, teamId, null, SystemActor.Instance, Now.AddMinutes(-2));
        if (submit)
        {
            registration.Submit(SystemActor.Instance, Now.AddMinutes(-1)).IsSuccess.ShouldBeTrue();
        }

        context.Add(registration);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return registration;
    }
}
