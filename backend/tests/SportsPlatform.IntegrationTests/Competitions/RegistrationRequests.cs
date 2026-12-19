using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>Requests to <c>…/editions/{editionId}/registrations</c> (S09 D8, D18) and registrations saved directly.</summary>
internal static class RegistrationRequests
{
    public static string RegistrationsPath(Guid competitionId, Guid editionId) => $"{EditionPath(competitionId, editionId)}/registrations";

    public static string RegistrationPath(Guid competitionId, Guid editionId, Guid registrationId) =>
        $"{RegistrationsPath(competitionId, editionId)}/{registrationId}";

    public static string DecisionPath(Guid competitionId, Guid editionId, Guid registrationId, string decision) =>
        $"{RegistrationPath(competitionId, editionId, registrationId)}/{decision}";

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
    /// A team's application saved directly (the team's routes come with S09-T3b): made two minutes before the test clock's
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
