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
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ListPlayerMemberships;

/// <summary>The list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListPlayerMembershipsRequest(
    [FromQuery(Name = "status")] string? Status,
    [FromQuery(Name = "onDate")] string? OnDate)
{
    private static readonly Dictionary<string, PlayerMembershipStatus> _statuses = Enum.GetValues<PlayerMembershipStatus>()
        .ToDictionary(value => MessageSerialization.EnumNamingPolicy.ConvertName(value.ToString()), StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Statuses => _statuses.Keys;

    public static bool TryParseStatus(string value, out PlayerMembershipStatus status) => _statuses.TryGetValue(value, out status);

    public static bool TryParseDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListPlayerMembershipsRequestValidator : AbstractValidator<ListPlayerMembershipsRequest>
{
    public ListPlayerMembershipsRequestValidator()
    {
        RuleFor(request => request.Status)
            .Must(status => status is null || ListPlayerMembershipsRequest.TryParseStatus(status, out _))
            .WithMessage($"'status' must be one of: {string.Join(", ", ListPlayerMembershipsRequest.Statuses)}.");
        RuleFor(request => request.OnDate)
            .Must(date => date is null || ListPlayerMembershipsRequest.TryParseDate(date, out _))
            .WithMessage("'onDate' must be a date (YYYY-MM-DD).");
    }
}

/// <summary>
/// A team's memberships (S08 D17), not paged (a squad is a few dozen rows): without a filter the open ones
/// (<c>ACTIVE</c> and <c>SUSPENDED</c>); <c>status</c> keeps one status; <c>onDate</c> keeps the members on that day,
/// whatever their status now, leaving out memberships ended as added in error. Sorted by shirt number as a number (without one last), then the person's display name.
/// </summary>
public sealed class ListPlayerMembershipsHandler(TeamOperationsDbContext context, ITeamDirectory teams, IPeopleDirectory people)
{
    public async Task<Result<ListPlayerMembershipsResponse>> HandleAsync(
        Guid teamId, ListPlayerMembershipsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if ((await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).Count == 0)
        {
            return TeamOperationsErrors.PlayerMembershipTeamNotFound;
        }

        var query = context.Set<PlayerMembership>().AsNoTracking().Where(m => m.TeamId == teamId);
        if (request.Status is { } statusText && ListPlayerMembershipsRequest.TryParseStatus(statusText, out var status))
        {
            query = query.Where(m => m.Status == status);
        }
        else if (request.OnDate is null)
        {
            query = query.Where(m => m.EndDate == null);
        }

        if (request.OnDate is { } dateText && ListPlayerMembershipsRequest.TryParseDate(dateText, out var day))
        {
            // A void membership (ended as added in error) made no one a member (review #149 Q1).
            query = query.Where(m => m.StartDate <= day && (m.EndDate == null || m.EndDate >= day)
                && m.EndReason != MembershipEndReason.AddedInError);
        }

        var rows = await query
            .Select(m => new { Membership = m, Version = EF.Property<uint>(m, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        var persons = (await people.GetSummariesAsync([.. rows.Select(r => r.Membership.PersonId)], cancellationToken))
            .ToDictionary(p => p.Id);
        var items = rows
            .Select(row => (row.Membership, row.Version, Person: persons[row.Membership.PersonId]))
            .OrderBy(row => row.Membership.ShirtNumber is null ? 1 : 0)
            .ThenBy(row => row.Membership.ShirtNumber is { } number ? ShirtNumbers.ValueOf(number) : 0)
            .ThenBy(row => row.Person.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Membership.StartDate)
            .ThenBy(row => row.Membership.Id)
            .Select(row => new PlayerMembershipSummaryResponse(
                row.Membership.Id,
                MemberPersonResponse.From(row.Person),
                row.Membership.StartDate,
                row.Membership.EndDate,
                row.Membership.Status,
                row.Membership.EndReason,
                row.Membership.Position,
                row.Membership.ShirtNumber,
                row.Membership.IsLoan,
                row.Version))
            .ToList();
        return Result.Success(new ListPlayerMembershipsResponse(items));
    }
}

internal static class ListPlayerMembershipsEndpoint
{
    public static void Map(IEndpointRouteBuilder memberships) => memberships
        .MapGet("", HandleAsync)
        .WithName("ListPlayerMemberships")
        .WithSummary("List a team's players")
        .WithDescription(
            "The team's memberships, not paged: without a filter the open ones (ACTIVE and SUSPENDED); `status` keeps one " +
            "status (ENDED for past players); `onDate` (YYYY-MM-DD) keeps the members on that day, whatever their status " +
            "now (a membership ended as ADDED_IN_ERROR made no one a member). Each with the person (id, display name, status, age status), dates, status, end reason, position, shirt " +
            "number, loan flag and `version`. Sorted by shirt number as a number (members without one last), then the " +
            "person's display name.")
        .RequireAction(TeamOperationsActions.PlayerMembershipRead)
        .ValidateRequest<ListPlayerMembershipsRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryValues("status", ListPlayerMembershipsRequest.Statuses)
        .ProducesErrors(TeamOperationsErrors.PlayerMembershipTeamNotFound);

    private static async Task<Results<Ok<ListPlayerMembershipsResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        [AsParameters] ListPlayerMembershipsRequest request,
        ListPlayerMembershipsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, request, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
