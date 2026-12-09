using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PersonMemberships;

/// <summary>
/// <c>/api/admin/v1/people/{personId}/player-memberships</c> and <c>…/staff-assignments</c> (S08 D17): a person's
/// memberships across the tenant's teams. Tenant-wide reads only: a person spans teams, so no team scope applies (a team
/// manager is refused).
/// </summary>
internal static class PersonMembershipsEndpoints
{
    public const string Tag = "Person memberships";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/people/{personId:guid}").WithTags(Tag);
}

/// <summary>
/// A person's player membership (S08 D17, D18): the team named as it was on the membership's start date, the dates,
/// status, position, shirt number and loan flag (<c>PUBLIC</c>); the end reason and the version (<c>INTERNAL</c>).
/// </summary>
public sealed record PersonPlayerMembershipResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] PlayerMembershipStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Public)] string? Position,
    [property: PersonalData(PersonalDataClass.Public)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Public)] bool IsLoan,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record PersonPlayerMembershipsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PersonPlayerMembershipResponse> Items);

/// <summary>A person's staff assignment (S08 D17, D18), as <see cref="PersonPlayerMembershipResponse"/> with the role.</summary>
public sealed record PersonStaffAssignmentResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Role,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] StaffAssignmentStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record PersonStaffAssignmentsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PersonStaffAssignmentResponse> Items);

/// <summary>
/// A person's player memberships and staff assignments in every team of the tenant (S08 D17), open and ended (those
/// ended as added in error too, with their end reason), newest first by start date; each team named as it was on the
/// membership's start date (S07 D8). An unknown person, or another tenant's, is not found.
/// </summary>
public sealed class PersonMembershipsHandler(TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people)
{
    public async Task<Result<PersonPlayerMembershipsResponse>> PlayersAsync(Guid personId, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(personId, cancellationToken))
        {
            return TeamOperationsErrors.PlayerMembershipPersonNotFound;
        }

        var rows = await context.Set<PlayerMembership>().AsNoTracking()
            .Where(m => m.PersonId == personId)
            .Select(m => new { Membership = m, Version = EF.Property<uint>(m, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        var named = await TeamsOnStartAsync([.. rows.Select(r => (r.Membership.TeamId, r.Membership.StartDate))], cancellationToken);
        return Result.Success(new PersonPlayerMembershipsResponse([.. rows
            .OrderByDescending(r => r.Membership.StartDate).ThenByDescending(r => r.Membership.Id)
            .Select(r => new PersonPlayerMembershipResponse(
                r.Membership.Id,
                named[(r.Membership.TeamId, r.Membership.StartDate)],
                r.Membership.Variant,
                r.Membership.StartDate,
                r.Membership.EndDate,
                r.Membership.Status,
                r.Membership.EndReason,
                r.Membership.Position,
                r.Membership.ShirtNumber,
                r.Membership.IsLoan,
                r.Version))]));
    }

    public async Task<Result<PersonStaffAssignmentsResponse>> StaffAsync(Guid personId, CancellationToken cancellationToken)
    {
        if (!await ExistsAsync(personId, cancellationToken))
        {
            return TeamOperationsErrors.StaffAssignmentPersonNotFound;
        }

        var rows = await context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => a.PersonId == personId)
            .Select(a => new { Assignment = a, Version = EF.Property<uint>(a, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        var named = await TeamsOnStartAsync([.. rows.Select(r => (r.Assignment.TeamId, r.Assignment.StartDate))], cancellationToken);
        return Result.Success(new PersonStaffAssignmentsResponse([.. rows
            .OrderByDescending(r => r.Assignment.StartDate).ThenByDescending(r => r.Assignment.Id)
            .Select(r => new PersonStaffAssignmentResponse(
                r.Assignment.Id,
                named[(r.Assignment.TeamId, r.Assignment.StartDate)],
                r.Assignment.Variant,
                r.Assignment.Role,
                r.Assignment.StartDate,
                r.Assignment.EndDate,
                r.Assignment.Status,
                r.Assignment.EndReason,
                r.Version))]));
    }

    private async Task<bool> ExistsAsync(Guid personId, CancellationToken cancellationToken) =>
        (await people.GetSummariesAsync([personId], cancellationToken)).Count == 1;

    /// <summary>Each team as named on each start date asked for: one directory read per distinct date (a person's history is short).</summary>
    private async Task<Dictionary<(Guid TeamId, DateOnly StartDate), MembershipTeamResponse>> TeamsOnStartAsync(
        IReadOnlyCollection<(Guid TeamId, DateOnly StartDate)> pairs, CancellationToken cancellationToken)
    {
        var named = new Dictionary<(Guid, DateOnly), MembershipTeamResponse>();
        foreach (var day in pairs.GroupBy(p => p.StartDate))
        {
            var summaries = await teams.GetSummariesAsync([.. day.Select(p => p.TeamId).Distinct()], day.Key, cancellationToken);
            foreach (var team in summaries)
            {
                named[(team.Id, day.Key)] = MembershipTeamResponse.From(team);
            }
        }

        return named;
    }
}

internal static class PersonMembershipsEndpoint
{
    public static void Map(IEndpointRouteBuilder person)
    {
        person.MapGet("/player-memberships", PlayersAsync)
            .WithName("ListPersonPlayerMemberships")
            .WithSummary("List a person's player memberships")
            .WithDescription(
                "The person's memberships in every team of the tenant, open and ended (one ended as ADDED_IN_ERROR too, " +
                "with its end reason), newest first by start date, not paged. Each with the team as it was named on the " +
                "membership's start date (id, name, slug, category), the variant, dates, status, end reason, position, shirt " +
                "number, loan flag and `version`. Tenant-wide only: a team manager can't read it.")
            .RequireAction(TeamOperationsActions.PlayerMembershipRead)
            .ProducesErrors(TeamOperationsErrors.PlayerMembershipPersonNotFound);
        person.MapGet("/staff-assignments", StaffAsync)
            .WithName("ListPersonStaffAssignments")
            .WithSummary("List a person's staff assignments")
            .WithDescription(
                "The person's staff assignments in every team of the tenant, open and ended (one ended as ADDED_IN_ERROR " +
                "too), newest first by start date, not paged. Each with the team as it was named on the assignment's start " +
                "date, the variant, role, dates, status, end reason and `version`. Tenant-wide only.")
            .RequireAction(TeamOperationsActions.StaffAssignmentRead)
            .ProducesErrors(TeamOperationsErrors.StaffAssignmentPersonNotFound);
    }

    private static async Task<Results<Ok<PersonPlayerMembershipsResponse>, ProblemHttpResult>> PlayersAsync(
        Guid personId, PersonMembershipsHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.PlayersAsync(personId, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }

    private static async Task<Results<Ok<PersonStaffAssignmentsResponse>, ProblemHttpResult>> StaffAsync(
        Guid personId, PersonMembershipsHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.StaffAsync(personId, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
