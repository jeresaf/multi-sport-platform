using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

/// <summary>A page of an edition's fixtures.</summary>
public sealed record ListFixturesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureResponse> Items,
    [property: PersonalData(PersonalDataClass.Internal)] PageInfo Page);

/// <summary>An edition's fixtures by stage and round, then start (undated last) and sequence (<c>fixture.read</c>, S10 D19).</summary>
public sealed class ListFixturesHandler(MatchOperationsDbContext context, FixtureReader reader, FixtureConflictFinder finder)
{
    public async Task<Result<ListFixturesResponse>> HandleAsync(
        Guid competitionId, Guid editionId, FixturesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await reader.FindEditionAsync(competitionId, editionId, cancellationToken) is not { } edition)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        var contests = Filter(context.Set<Contest>().Where(c => c.EditionId == editionId), query);
        if (query.OnlyConflicts)
        {
            var conflicting = (await finder.FindAsync(edition, contestIds: null, cancellationToken)).Keys.ToList();
            contests = contests.Where(c => conflicting.Contains(c.Id));
        }

        if (query.After is { } after)
        {
            contests = After(contests, after);
        }

        // The ID separates a pairing's cancelled contest from its replacement, and contests of different draws.
        var rows = await reader.ReadAsync(
            edition,
            contests.OrderBy(c => c.StagePosition).ThenBy(c => c.RoundNumber)
                .ThenBy(c => c.StartsAt == null).ThenBy(c => c.StartsAt).ThenBy(c => c.Sequence).ThenBy(c => c.Id)
                .Take(query.Limit + 1),
            cancellationToken);
        var hasMore = rows.Count > query.Limit;
        var page = rows.Take(query.Limit).ToList();
        var last = hasMore ? page[^1] : null;
        var next = last is null
            ? null
            : new FixtureCursor(last.Stage.Position, last.Round.Number, last.Schedule?.StartsAt, last.Sequence, last.Id).Encode();
        return Result.Success(new ListFixturesResponse(page, new PageInfo(next, hasMore)));
    }

    // Undated fixtures come last in their round.
    private static IQueryable<Contest> After(IQueryable<Contest> contests, FixtureCursor after) =>
        after.StartsAt is { } startsAt
            ? contests.Where(c =>
                c.StagePosition > after.StagePosition
                || (c.StagePosition == after.StagePosition && (c.RoundNumber > after.RoundNumber
                    || (c.RoundNumber == after.RoundNumber && (c.StartsAt == null || c.StartsAt > startsAt
                        || (c.StartsAt == startsAt && (c.Sequence > after.Sequence
                            || (c.Sequence == after.Sequence && c.Id.CompareTo(after.Id) > 0))))))))
            : contests.Where(c =>
                c.StagePosition > after.StagePosition
                || (c.StagePosition == after.StagePosition && (c.RoundNumber > after.RoundNumber
                    || (c.RoundNumber == after.RoundNumber && c.StartsAt == null && (c.Sequence > after.Sequence
                        || (c.Sequence == after.Sequence && c.Id.CompareTo(after.Id) > 0))))));

    private static IQueryable<Contest> Filter(IQueryable<Contest> contests, FixturesQuery query)
    {
        if (query.StageId is { } stage)
        {
            contests = contests.Where(c => c.StageId == stage);
        }

        if (query.RoundId is { } round)
        {
            contests = contests.Where(c => c.RoundId == round);
        }

        if (query.Publication is { } publication)
        {
            contests = contests.Where(c => c.Publication == publication);
        }

        if (query.Status is { } status)
        {
            contests = contests.Where(c => c.Status == status);
        }

        if (query.TeamId is { } team)
        {
            contests = contests.Where(c => c.Participants.Any(p => p.TeamId == team));
        }

        if (query.From is { } from)
        {
            contests = contests.Where(c => c.LocalDate >= from);
        }

        if (query.To is { } to)
        {
            contests = contests.Where(c => c.LocalDate <= to);
        }

        return contests;
    }
}

/// <summary><c>GET …/fixtures</c>.</summary>
internal static class ListFixturesEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapGet("", HandleAsync)
        .WithName("ListFixtures")
        .WithSummary("List an edition's fixtures")
        .WithDescription(
            "The edition's fixtures by stage and round, then start (undated last) and sequence. Filters, combined with AND: `stageId`, `roundId`, " +
            "`publication`, `status`, `teamId` (either side), and `from` and `to` (days as YYYY-MM-DD, both included, of the " +
            "fixture's own time zone; undated fixtures are left out), and `conflicts=true` (only drafts with a conflict). `schedule` is null without a date, as a postponed fixture is, `venue` without a venue. " +
            "A side is an entrant with its team, named as on the fixture's day (as today without one), or " +
            "names the pairing whose winner or loser takes it. `structureChanged` marks a fixture that isn't of the published " +
            "structure (a new draw since, or none published now); `entrantRemoved`, and `removed` on the side, one whose " +
            "entrant was withdrawn or disqualified. `conflicts` lists what is wrong with a draft's schedule, each with its `severity` " +
            "(REFUSE stops its publication, WARN asks to review it) and the `other` fixture, one of this edition or a published one " +
            "of any: ENTRANT_OVERLAP and VENUE_OVERLAP by the tenant's fixture policy, VENUE_UNAVAILABLE, VENUE_VARIANT_UNLISTED, " +
            "OUTSIDE_EDITION, and BEFORE_FEEDER when it starts before the fixture that fills its slot should be over, or ends after a published one whose slot it fills starts. `limit` is 1–100 (50). An edition of another competition is " +
            "FIXTURE_EDITION_NOT_FOUND. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.FixtureRead)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .ValidateRequest<ListFixturesRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryUuid("stageId")
        .DocumentsQueryUuid("roundId")
        .DocumentsQueryValues("publication", ListFixturesRequest.Publications)
        .DocumentsQueryValues("status", ListFixturesRequest.Statuses)
        .DocumentsQueryUuid("teamId")
        .DocumentsQueryValues("conflicts", ListFixturesRequest.ConflictsValues)
        .DocumentsQueryInteger("limit", 1, ListFixturesRequest.MaxLimit, ListFixturesRequest.DefaultLimit)
        .ProducesErrors(MatchOperationsErrors.FixtureEditionNotFound);

    private static async Task<Results<Ok<ListFixturesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [AsParameters] ListFixturesRequest request,
        ListFixturesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, request.ToQuery(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
