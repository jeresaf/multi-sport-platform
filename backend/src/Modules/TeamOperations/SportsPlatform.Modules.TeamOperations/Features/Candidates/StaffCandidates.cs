using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Candidates;

/// <summary>
/// The people who could join a team's staff (S08 D15, D17): <c>q</c> matched as the People directory does among those
/// whose open staff profile holds a capability for the team's variant (and <c>role</c>, a <c>staff_roles</c> code of the
/// variant's latest definition, when given; <c>422 STAFF_ASSIGNMENT_ROLE_UNKNOWN</c> otherwise), at most
/// <see cref="CandidatesEndpoints.Limit"/>, each with their open staff assignments in that variant.
/// </summary>
public sealed class StaffCandidatesHandler(
    TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people, ISportDefinitions definitions)
{
    public async Task<(CandidatesResponse? Response, FieldRefusal? Refusal)> HandleAsync(
        Guid teamId, StaffCandidatesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return (null, new FieldRefusal(TeamOperationsErrors.StaffAssignmentTeamNotFound));
        }

        if (request.Role is { } role)
        {
            var definition = await definitions.GetAsync(team.Variant, version: null, cancellationToken);
            if (definition is null || !definition.StaffRoles.Any(r => string.Equals(r.Code, role, StringComparison.Ordinal)))
            {
                return (null, new FieldRefusal(TeamOperationsErrors.StaffAssignmentRoleUnknown, "role"));
            }
        }

        var found = await people.SearchAsync(
            request.Q!, PeopleSearchFilter.Staff(team.Variant, request.Role), CandidatesEndpoints.Limit, cancellationToken);
        var ids = found.Select(p => p.Id).ToArray();
        var open = await context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => ids.Contains(a.PersonId) && a.Variant == team.Variant && a.EndDate == null)
            .ToListAsync(cancellationToken);
        var teamsById = await CandidateTeams.ByIdAsync(teams, open.Select(a => a.TeamId), cancellationToken);
        var byPerson = open.ToLookup(a => a.PersonId);
        return (new CandidatesResponse([.. found.Select(person => new CandidateResponse(
            CandidatePersonResponse.From(person),
            [.. byPerson[person.Id]
                .OrderBy(a => a.StartDate).ThenBy(a => a.Id)
                .Select(a => new CandidateMembershipResponse(a.Id, teamsById[a.TeamId], a.StartDate, false, a.Role))]))]), null);
    }
}

internal static class StaffCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder team) => team
        .MapGet("/staff-candidates", HandleAsync)
        .WithName("ListStaffCandidates")
        .WithSummary("Search people who could join a team's staff")
        .WithDescription(
            "People matching `q` (a name or an alias by prefix or similarity, an external identifier exactly) whose staff " +
            "profile holds a capability for the team's sport variant, and for `role` (a staff role code of the sport) when " +
            "given; archived people are left out. At most 20, sorted by last name, first name. Each with the birth year, age " +
            "status and status, and the person's open staff assignments in the variant (team, role, since when).")
        .RequireAction(TeamOperationsActions.StaffAssignmentCandidates)
        .ValidateRequest<StaffCandidatesRequest>(CommonErrors.InvalidQuery)
        .ProducesErrors(TeamOperationsErrors.StaffAssignmentTeamNotFound, TeamOperationsErrors.StaffAssignmentRoleUnknown);

    private static async Task<Results<Ok<CandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        [AsParameters] StaffCandidatesRequest request,
        StaffCandidatesHandler handler,
        CancellationToken cancellationToken)
    {
        var (response, refusal) = await handler.HandleAsync(teamId, request, cancellationToken);
        return refusal is not null ? refusal.ToProblem() : TypedResults.Ok(response!);
    }
}
