using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.Candidates.ListStaffCandidates;

/// <summary>The staff search's query parameters: <c>q</c>, an optional staff role code of the team's variant and <c>past</c>.</summary>
public sealed record StaffCandidatesRequest(
    [FromQuery(Name = "q")] string? Q, [FromQuery(Name = "role")] string? Role, [FromQuery(Name = "past")] string? Past)
{
    public const int RoleMaxLength = 50;
}

public sealed class StaffCandidatesRequestValidator : AbstractValidator<StaffCandidatesRequest>
{
    public StaffCandidatesRequestValidator()
    {
        SearchTextRules.Apply(RuleFor(request => request.Q));
        RuleFor(request => request.Role)
            .Must(role => role is null || (!string.IsNullOrWhiteSpace(role) && role.Length <= StaffCandidatesRequest.RoleMaxLength))
            .WithMessage($"'role' must be a staff role code of at most {StaffCandidatesRequest.RoleMaxLength} characters.");
        SearchTextRules.ApplyPast(RuleFor(request => request.Past));
    }
}

/// <summary>
/// The people who could join a team's staff (S08 D15, D17): <c>q</c> matched as the People directory does among those
/// whose open staff profile holds a capability for the team's variant (and <c>role</c>, a <c>staff_roles</c> code of the
/// variant's latest definition, when given; <c>422 STAFF_ASSIGNMENT_ROLE_UNKNOWN</c> otherwise). With <c>past=true</c>,
/// anyone, archived people included (a past assignment only needs the person to exist, D3). At most
/// <see cref="CandidatesEndpoints.Limit"/>, each with the staff profile's status and their open staff assignments in that
/// variant.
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
            request.Q!,
            PeopleSearchFilter.Staff(team.Variant, request.Role, SearchTextRules.IsPast(request.Past)),
            CandidatesEndpoints.Limit,
            cancellationToken);
        var ids = found.Items.Select(p => p.Id).ToArray();
        var open = await context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => ids.Contains(a.PersonId) && a.Variant == team.Variant && a.EndDate == null)
            .ToListAsync(cancellationToken);
        var teamsById = await CandidateTeams.ByIdAsync(teams, open.Select(a => a.TeamId), cancellationToken);
        var byPerson = open.ToLookup(a => a.PersonId);
        return (new CandidatesResponse(
            [.. found.Items.Select(person => new CandidateResponse(
                CandidatePersonResponse.From(person),
                [.. byPerson[person.Id]
                    .OrderBy(a => a.StartDate).ThenBy(a => a.Id)
                    .Select(a => new CandidateMembershipResponse(a.Id, teamsById[a.TeamId], a.StartDate, null, a.Role))]))],
            found.HasMore), null);
    }
}

internal static class StaffCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder team) => team
        .MapGet("/staff-candidates", HandleAsync)
        .WithName("ListStaffCandidates")
        .WithSummary("Search people who could join a team's staff")
        .WithDescription(
            "People matching `q` (a name or an alias by prefix or similarity, an external identifier exactly). Without " +
            "`past=true`, only those whose staff profile holds a capability for the team's sport variant, and for `role` (a " +
            "staff role code of the sport, at most 50 characters) when given, archived people left out. " +
            CandidatesEndpoints.Rules +
            " Each also with the person's open staff assignments in the variant (team, role, since when).")
        .RequireAction(TeamOperationsActions.StaffAssignmentCandidates)
        .ValidateRequest<StaffCandidatesRequest>(CommonErrors.InvalidQuery)
        .DocumentsSearch()
        .DocumentsQueryText("role", 1, StaffCandidatesRequest.RoleMaxLength, required: false)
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
