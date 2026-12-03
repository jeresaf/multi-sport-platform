using System.Globalization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ListStaffAssignments;

/// <summary>The list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListStaffAssignmentsRequest(
    [FromQuery(Name = "status")] string? Status,
    [FromQuery(Name = "onDate")] string? OnDate)
{
    private static readonly Dictionary<string, StaffAssignmentStatus> _statuses = Enum.GetValues<StaffAssignmentStatus>()
        .ToDictionary(value => MessageSerialization.EnumNamingPolicy.ConvertName(value.ToString()), StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Statuses => _statuses.Keys;

    public static bool TryParseStatus(string value, out StaffAssignmentStatus status) => _statuses.TryGetValue(value, out status);

    public static bool TryParseDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListStaffAssignmentsRequestValidator : AbstractValidator<ListStaffAssignmentsRequest>
{
    public ListStaffAssignmentsRequestValidator()
    {
        RuleFor(request => request.Status)
            .Must(status => status is null || ListStaffAssignmentsRequest.TryParseStatus(status, out _))
            .WithMessage($"'status' must be one of: {string.Join(", ", ListStaffAssignmentsRequest.Statuses)}.");
        RuleFor(request => request.OnDate)
            .Must(date => date is null || ListStaffAssignmentsRequest.TryParseDate(date, out _))
            .WithMessage("'onDate' must be a date (YYYY-MM-DD).");
    }
}

/// <summary>
/// A team's staff assignments (S08 D17), not paged: without a filter the open ones (<c>ACTIVE</c> and
/// <c>SUSPENDED</c>); <c>status</c> keeps one status; <c>onDate</c> keeps the assignments on that day, whatever their
/// status now, leaving out those ended as added in error. Sorted by role in the order the variant's latest definition
/// lists its staff roles (a role it no longer lists last, by code), then the person's display name.
/// </summary>
public sealed class ListStaffAssignmentsHandler(
    TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people, ISportDefinitions definitions)
{
    public async Task<Result<ListStaffAssignmentsResponse>> HandleAsync(
        Guid teamId, ListStaffAssignmentsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var team = (await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).SingleOrDefault();
        if (team is null)
        {
            return TeamOperationsErrors.StaffAssignmentTeamNotFound;
        }

        var query = context.Set<StaffAssignment>().AsNoTracking().Where(a => a.TeamId == teamId);
        if (request.Status is { } statusText && ListStaffAssignmentsRequest.TryParseStatus(statusText, out var status))
        {
            query = query.Where(a => a.Status == status);
        }
        else if (request.OnDate is null)
        {
            query = query.Where(a => a.EndDate == null);
        }

        if (request.OnDate is { } dateText && ListStaffAssignmentsRequest.TryParseDate(dateText, out var day))
        {
            query = query.Where(a => a.StartDate <= day && (a.EndDate == null || a.EndDate >= day)
                && a.EndReason != MembershipEndReason.AddedInError);
        }

        var rows = await query
            .Select(a => new { Assignment = a, Version = EF.Property<uint>(a, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        var persons = (await people.GetSummariesAsync([.. rows.Select(r => r.Assignment.PersonId)], cancellationToken))
            .ToDictionary(p => p.Id);
        var definition = await definitions.GetAsync(team.Variant, version: null, cancellationToken);
        var roleOrder = (definition?.StaffRoles ?? [])
            .Select((role, index) => (role.Code, index))
            .ToDictionary(r => r.Code, r => r.index, StringComparer.Ordinal);
        var items = rows
            .Select(row => (row.Assignment, row.Version, Person: persons[row.Assignment.PersonId]))
            .OrderBy(row => roleOrder.GetValueOrDefault(row.Assignment.Role, int.MaxValue))
            .ThenBy(row => row.Assignment.Role, StringComparer.Ordinal)
            .ThenBy(row => row.Person.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Assignment.StartDate)
            .ThenBy(row => row.Assignment.Id)
            .Select(row => new StaffAssignmentSummaryResponse(
                row.Assignment.Id,
                MemberPersonResponse.From(row.Person),
                row.Assignment.Role,
                row.Assignment.StartDate,
                row.Assignment.EndDate,
                row.Assignment.Status,
                row.Assignment.EndReason,
                row.Version))
            .ToList();
        return Result.Success(new ListStaffAssignmentsResponse(items));
    }
}

internal static class ListStaffAssignmentsEndpoint
{
    public static void Map(IEndpointRouteBuilder assignments) => assignments
        .MapGet("", HandleAsync)
        .WithName("ListStaffAssignments")
        .WithSummary("List a team's staff")
        .WithDescription(
            "The team's staff assignments, not paged: without a filter the open ones (ACTIVE and SUSPENDED); `status` keeps " +
            "one status (ENDED for past staff); `onDate` (YYYY-MM-DD) keeps the assignments on that day, whatever their " +
            "status now (one ended as ADDED_IN_ERROR was no one's assignment). Each with the person (id, display name, " +
            "status, age status), role, dates, status, end reason and `version`. Sorted by role in the order the sport's " +
            "definition lists its staff roles, then the person's display name.")
        .RequireAction(TeamOperationsActions.StaffAssignmentRead)
        .ValidateRequest<ListStaffAssignmentsRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryValues("status", ListStaffAssignmentsRequest.Statuses)
        .ProducesErrors(TeamOperationsErrors.StaffAssignmentTeamNotFound);

    private static async Task<Results<Ok<ListStaffAssignmentsResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        [AsParameters] ListStaffAssignmentsRequest request,
        ListStaffAssignmentsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, request, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
