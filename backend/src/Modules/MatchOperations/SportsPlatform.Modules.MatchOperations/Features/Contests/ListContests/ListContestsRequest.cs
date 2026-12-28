using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;

/// <summary>
/// The board's filters, combined with AND. Without <paramref name="From"/> and <paramref name="To"/> it is the tenant's
/// today; with one of them the other end is open. <paramref name="After"/> is the previous page's last contest.
/// </summary>
public sealed record ContestsQuery(
    DateOnly? From, DateOnly? To, ContestStatus? Status, Guid? VenueId, Guid? TeamId, int Limit, PublishedFixtureCursor? After);

/// <summary>The board's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListContestsRequest(
    [FromQuery(Name = "from")] string? From,
    [FromQuery(Name = "to")] string? To,
    [FromQuery(Name = "status")] string? Status,
    [FromQuery(Name = "venueId")] string? VenueId,
    [FromQuery(Name = "teamId")] string? TeamId,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    /// <summary>The query; call it only after the validator accepted the request.</summary>
    public ContestsQuery ToQuery()
    {
        var limit = ListFixturesRequest.DefaultLimit;
        if (Limit is not null && !ListFixturesRequest.TryParseLimit(Limit, out limit))
        {
            throw NotValidated();
        }

        PublishedFixtureCursor? after = null;
        if (Cursor is not null)
        {
            after = PublishedFixtureCursor.TryDecode(Cursor, out var cursor) ? cursor : throw NotValidated();
        }

        return new ContestsQuery(
            DateOf(From), DateOf(To), Status is null ? null : ListFixturesRequest.StatusOf(Status), IdOf(VenueId), IdOf(TeamId), limit, after);
    }

    private static Guid? IdOf(string? value) =>
        value is null ? null : ListFixturesRequest.TryParseId(value, out var id) ? id : throw NotValidated();

    private static DateOnly? DateOf(string? value) =>
        value is null ? null : ListFixturesRequest.TryParseDate(value, out var date) ? date : throw NotValidated();

    private static InvalidOperationException NotValidated() => new("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListContestsRequestValidator : AbstractValidator<ListContestsRequest>
{
    public ListContestsRequestValidator()
    {
        RuleFor(request => request.From).Must(BeDateOrNull).WithMessage("'from' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To).Must(BeDateOrNull).WithMessage("'to' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To)
            .Must((request, value) =>
                request.From is null || value is null
                || !ListFixturesRequest.TryParseDate(request.From, out var from) || !ListFixturesRequest.TryParseDate(value, out var to)
                || from <= to)
            .WithMessage("'to' must not be before 'from'.");
        RuleFor(request => request.Status)
            .Must(status => status is null || ListFixturesRequest.IsStatus(status))
            .WithMessage($"'status' must be one of: {string.Join(", ", ListFixturesRequest.Statuses)}.");
        RuleFor(request => request.VenueId).Must(BeIdOrNull).WithMessage("'venueId' must be a UUID.");
        RuleFor(request => request.TeamId).Must(BeIdOrNull).WithMessage("'teamId' must be a UUID.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListFixturesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListFixturesRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || PublishedFixtureCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");
    }

    private static bool BeDateOrNull(string? value) => value is null || ListFixturesRequest.TryParseDate(value, out _);

    private static bool BeIdOrNull(string? value) => value is null || ListFixturesRequest.TryParseId(value, out _);
}
