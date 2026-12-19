using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.Modules.Competitions.Features.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;

/// <summary>
/// <c>/api/admin/v1/teams/{teamId}/…</c> (S09 D15, Q77): the team's door to the Competitions API. Every route is scoped by
/// <c>TEAM</c>, so a team manager reaches their team's registrations here, never through the competition's routes. Each
/// handler checks that the team is the organisation's (<c>COMPETITION_TEAM_NOT_FOUND</c>) and that a registration in the
/// route is the team's (<c>REGISTRATION_NOT_FOUND</c>).
/// </summary>
internal static class TeamRegistrationsEndpoints
{
    public const string TeamIdRouteValue = "teamId";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup($"/teams/{{{TeamIdRouteValue}:guid}}").WithTags(CompetitionsEndpoints.Tag);
}
