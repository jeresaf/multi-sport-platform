using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.TeamFixtures;

/// <summary>A page of a team's published fixtures.</summary>
public sealed record ListTeamFixturesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<TeamFixtureResponse> Items,
    [property: PersonalData(PersonalDataClass.Internal)] PageInfo Page);

/// <summary>
/// A published fixture as its teams see it (S10 D19): what fans see, and when it should be over. <c>localDate</c> is its day
/// in <c>timeZone</c>. A postponed one has no <c>schedule</c>; it stays on the last day it had, and <c>previousStartsAt</c> is
/// when it was to start. <c>rescheduled</c> says it was moved since it was published, with <c>previousStartsAt</c> when its
/// time changed.
/// </summary>
public sealed record TeamFixtureResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureCompetitionResponse Competition,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Internal)] string StageCode,
    [property: PersonalData(PersonalDataClass.Internal)] string RoundCode,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly LocalDate,
    [property: PersonalData(PersonalDataClass.Internal)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse? Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool Rescheduled,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? PreviousStartsAt,
    [property: PersonalData(PersonalDataClass.Internal)] string? PublicNote);

public sealed record TeamFixtureCompetitionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string Name,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShortName);

public sealed record TeamFixtureEditionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string Label);

/// <summary>A side: a team, named as on the fixture's day, or the pairing whose winner or loser takes the place.</summary>
public sealed record TeamFixtureSideResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ParticipantKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] string? SourcePairingCode)
{
    public static TeamFixtureSideResponse Of(PublishedSide side)
    {
        ArgumentNullException.ThrowIfNull(side);
        return new(side.Kind, side.Team is { } team ? FixtureReader.ToResponse(team) : null, side.SourcePairingCode);
    }
}

/// <summary>The list's days, both included, and page; <paramref name="After"/> is the previous page's last fixture.</summary>
public sealed record TeamFixturesQuery(DateOnly? From, DateOnly? To, int Limit, PublishedFixtureCursor? After);

/// <summary>The list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListTeamFixturesRequest(
    [FromQuery(Name = "from")] string? From,
    [FromQuery(Name = "to")] string? To,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    /// <summary>The query; call it only after the validator accepted the request.</summary>
    public TeamFixturesQuery ToQuery()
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

        return new TeamFixturesQuery(DateOf(From), DateOf(To), limit, after);
    }

    private static DateOnly? DateOf(string? value) =>
        value is null ? null : ListFixturesRequest.TryParseDate(value, out var date) ? date : throw NotValidated();

    private static InvalidOperationException NotValidated() => new("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListTeamFixturesRequestValidator : AbstractValidator<ListTeamFixturesRequest>
{
    public ListTeamFixturesRequestValidator()
    {
        RuleFor(request => request.From).Must(BeDateOrNull).WithMessage("'from' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To).Must(BeDateOrNull).WithMessage("'to' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To)
            .Must((request, value) =>
                request.From is null || value is null
                || !ListFixturesRequest.TryParseDate(request.From, out var from) || !ListFixturesRequest.TryParseDate(value, out var to)
                || from <= to)
            .WithMessage("'to' must not be before 'from'.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListFixturesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListFixturesRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || PublishedFixtureCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");
    }

    private static bool BeDateOrNull(string? value) => value is null || ListFixturesRequest.TryParseDate(value, out _);
}

/// <summary>
/// A team's published fixtures (<c>fixture.read</c> at the team, S10 D19), whatever the team's status or its competitions':
/// unlike the public site, it keeps the fixtures of archived competitions. The internal reasons of changes stay with those
/// who manage the edition.
/// </summary>
public sealed class ListTeamFixturesHandler(PublishedFixtureReader reader, ITeamDirectory teams)
{
    public async Task<Result<ListTeamFixturesResponse>> HandleAsync(Guid teamId, TeamFixturesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if ((await teams.GetSummariesAsync([teamId], onDate: null, cancellationToken)).Count == 0)
        {
            return MatchOperationsErrors.FixtureTeamNotFound;
        }

        var (items, next) = await reader.ReadPageAsync(
            reader.Published().OfTeam(teamId).Between(query.From, query.To), query.Limit, query.After, cancellationToken);
        return Result.Success(new ListTeamFixturesResponse([.. items.Select(ToResponse)], new PageInfo(next, next is not null)));
    }

    private static TeamFixtureResponse ToResponse(PublishedFixtureView fixture)
    {
        var (contest, edition) = (fixture.Contest, fixture.Edition);
        return new TeamFixtureResponse(
            contest.Id,
            new TeamFixtureCompetitionResponse(edition.Competition.Id, edition.Competition.Name, edition.Competition.ShortName),
            new TeamFixtureEditionResponse(edition.Id, edition.Label),
            contest.StageCode,
            contest.RoundCode,
            TeamFixtureSideResponse.Of(fixture.Home),
            TeamFixtureSideResponse.Of(fixture.Away),
            fixture.Version.LocalDate,
            fixture.Version.TimeZone,
            FixtureReader.ScheduleOf(contest),
            fixture.Venue is { } venue ? FixtureReader.ToResponse(venue) : null,
            contest.Status,
            fixture.Rescheduled,
            fixture.PreviousStartsAt,
            fixture.PublicNote);
    }
}

/// <summary><c>GET /api/admin/v1/teams/{teamId}/fixtures</c>, the team's door (S10 D19).</summary>
internal static class ListTeamFixturesEndpoint
{
    private const string _teamIdRouteValue = "teamId";

    public static void Map(IEndpointRouteBuilder admin) => admin
        .MapGet($"/teams/{{{_teamIdRouteValue}:guid}}/fixtures", HandleAsync)
        .WithTags("Fixtures")
        .WithName("ListTeamFixtures")
        .WithSummary("List a team's published fixtures")
        .WithDescription(
            "The team's published fixtures in every competition, archived ones included, by day, start and ID; never drafts. " +
            "`from` and `to` are days (YYYY-MM-DD, both included) of the fixture's own time zone. A side is a team, named as on " +
            "the fixture's day, or the pairing whose winner or loser takes the place. A postponed fixture has no `schedule` and " +
            "stays on the last day it had (`localDate`), with that start in `previousStartsAt`. `rescheduled` marks one moved " +
            "since it was published, with its earlier start in `previousStartsAt` when that changed. `publicNote` is the note of " +
            "its latest change. `limit` is 1–100 (50). A team that isn't the organisation's is FIXTURE_TEAM_NOT_FOUND. " +
            "Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.FixtureRead)
        .ScopedBy(AssignmentScope.Team, _teamIdRouteValue)
        .ValidateRequest<ListTeamFixturesRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryInteger("limit", 1, ListFixturesRequest.MaxLimit, ListFixturesRequest.DefaultLimit)
        .ProducesErrors(MatchOperationsErrors.FixtureTeamNotFound);

    private static async Task<Results<Ok<ListTeamFixturesResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId, [AsParameters] ListTeamFixturesRequest request, ListTeamFixturesHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, request.ToQuery(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
