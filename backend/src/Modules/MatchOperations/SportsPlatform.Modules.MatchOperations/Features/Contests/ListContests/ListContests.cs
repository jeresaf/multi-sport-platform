using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.TeamFixtures;
using SportsPlatform.Modules.Tenancy.Contracts.Access;
using SportsPlatform.Modules.Tenancy.Contracts.Settings;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;

/// <summary>
/// A page of the match board (S11 D2). <c>from</c> and <c>to</c> are the days it covers, null for an open end: the tenant's
/// today when the request named neither.
/// </summary>
public sealed record ListContestsResponse(
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? From,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly? To,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<ContestListItemResponse> Items,
    [property: PersonalData(PersonalDataClass.Internal)] PageInfo Page);

/// <summary>
/// A published contest on the board. <c>localDate</c> is its day in <c>timeZone</c>. A postponed one has no <c>schedule</c>; it
/// stays on the last day it had, and <c>previousStartsAt</c> is when it was to start. <c>rescheduled</c> says it was moved since
/// it was published, with <c>previousStartsAt</c> when its time changed. <c>startingSoon</c> and <c>late</c> are derived, as of
/// the answer. <c>officialFlags</c> are the kinds of problem its officials have (S11 D5), which their list details.
/// <c>failedChecks</c> are the readiness checks it fails (S11 D10), empty unless it is still to start; an approved lineup counts
/// without being judged again, so the contest's own read may add one.
/// </summary>
public sealed record ContestListItemResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] ContestCompetitionResponse Competition,
    [property: PersonalData(PersonalDataClass.Internal)] ContestEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Internal)] string StageCode,
    [property: PersonalData(PersonalDataClass.Internal)] string RoundCode,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] TeamFixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly LocalDate,
    [property: PersonalData(PersonalDataClass.Internal)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse? Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool StartingSoon,
    [property: PersonalData(PersonalDataClass.Internal)] bool Late,
    [property: PersonalData(PersonalDataClass.Internal)] bool Rescheduled,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? PreviousStartsAt,
    [property: PersonalData(PersonalDataClass.Internal)] string? PublicNote,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<OfficialFlagCode> OfficialFlags,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<ContestCheck> FailedChecks);

/// <summary>
/// The tenant's published contests, or one competition's (<c>contest.read</c>, S11 D2), by day, start and ID, archived
/// competitions' included. The number of queries doesn't grow with the contests on the page, only with
/// the sports of those that have officials.
/// </summary>
public sealed class ListContestsHandler(
    PublishedFixtureReader reader,
    OfficialChecks checks,
    ContestReadiness readiness,
    ICompetitionDirectory competitions,
    ITenantAccess tenantAccess,
    ITenantSettings settings,
    ITenantContext tenantContext,
    TimeProvider timeProvider)
{
    public async Task<Result<ListContestsResponse>> HandleAsync(Guid? competitionId, ContestsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (competitionId is { } named && !await competitions.ExistsAsync(named, cancellationToken))
        {
            return MatchOperationsErrors.FixtureCompetitionNotFound;
        }

        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("The match board is read under a tenant.");
        var now = timeProvider.GetUtcNow();
        var (from, to) = (query.From, query.To);
        if (from is null && to is null)
        {
            from = to = await tenantAccess.GetDayAsync(tenantId, now, cancellationToken);
        }

        var contests = reader.Published().Between(from, to);
        if (competitionId is { } competition)
        {
            contests = contests.Where(f => f.Contest.CompetitionId == competition);
        }

        if (query.Status is { } status)
        {
            contests = contests.Where(f => f.Contest.Status == status);
        }

        if (query.VenueId is { } venue)
        {
            contests = contests.Where(f => f.Contest.VenueId == venue);
        }

        if (query.TeamId is { } team)
        {
            contests = contests.OfTeam(team);
        }

        var (items, next) = await reader.ReadPageAsync(contests, query.Limit, query.After, cancellationToken);
        var flags = await checks.FlagCodesAsync([.. items.Select(i => i.Contest)], cancellationToken);
        var failing = await readiness.FailingAsync([.. items.Select(i => i.Contest)], cancellationToken);
        var window = TimeSpan.FromMinutes(await settings.GetStartingSoonMinutesAsync(tenantId, cancellationToken));
        return Result.Success(new ListContestsResponse(
            from,
            to,
            [
                .. items.Select(item => ToResponse(
                    item, now, window, flags.GetValueOrDefault(item.Contest.Id) ?? [], failing.GetValueOrDefault(item.Contest.Id) ?? [])),
            ], new PageInfo(next, next is not null)));
    }

    private static ContestListItemResponse ToResponse(
        PublishedFixtureView fixture, DateTimeOffset now, TimeSpan window, IReadOnlyList<OfficialFlagCode> officialFlags,
        IReadOnlyList<ContestCheck> failedChecks)
    {
        var (contest, edition, competition) = (fixture.Contest, fixture.Edition, fixture.Edition.Competition);
        return new ContestListItemResponse(
            contest.Id,
            new ContestCompetitionResponse(competition.Id, competition.Name, competition.ShortName, competition.Variant),
            new ContestEditionResponse(edition.Id, edition.Label),
            contest.StageCode,
            contest.RoundCode,
            TeamFixtureSideResponse.Of(fixture.Home),
            TeamFixtureSideResponse.Of(fixture.Away),
            fixture.Version.LocalDate,
            fixture.Version.TimeZone,
            FixtureReader.ScheduleOf(contest),
            fixture.Venue is { } venue ? FixtureReader.ToResponse(venue) : null,
            contest.Status,
            ContestTiming.IsStartingSoon(contest.Status, contest.StartsAt, now, window),
            ContestTiming.IsLate(contest.Status, contest.StartsAt, now),
            fixture.Rescheduled,
            fixture.PreviousStartsAt,
            fixture.PublicNote,
            officialFlags,
            failedChecks);
    }
}

/// <summary>
/// The match board's two doors (S11 D2): <c>GET /api/admin/v1/contests</c>, every competition's, for roles held tenant-wide,
/// and <c>GET /api/admin/v1/competitions/{competitionId}/contests</c>, one competition's.
/// </summary>
internal static class ListContestsEndpoints
{
    private const string _description =
        "by day, start and ID; never drafts. `from` and `to` are days (YYYY-MM-DD, both included) of the contest's own time zone: " +
        "without either, the organisation's today; with one, the other end is open. The answer's `from` and `to` are the days it " +
        "covers: send them with `cursor` for the next page. `status`, `venueId` and `teamId` (either side) narrow it; an unknown one " +
        "matches nothing. A postponed contest has no `schedule` and stays on the last day it had (`localDate`), with that start in " +
        "`previousStartsAt`. `startingSoon`: it hasn't started and does so within the organisation's setting; `late`: it hasn't " +
        "started more than 15 minutes after its planned start. `officialFlags`: CONFLICT when one of its officials has another contest " +
        "at that time, LICENCE_EXPIRED when one's licence ends before its day (before today for a postponed one); none once it has " +
        "ended, or is abandoned or cancelled. The contest's officials say whose, and ties to its teams. `failedChecks`: what still " +
        "keeps it from starting, as in its `readiness`, but without judging an approved lineup's players again; empty unless it is " +
        "still to start. `limit` is 1–100 (50). Available while the tenant is read-only.";

    public static void Map(IEndpointRouteBuilder admin)
    {
        Describe(admin.MapGet("/contests", (
                [AsParameters] ListContestsRequest request, ListContestsHandler handler, CancellationToken cancellationToken) =>
                HandleAsync(null, request, handler, cancellationToken)))
            .WithName("ListContests")
            .WithSummary("List the organisation's contests")
            .WithDescription($"The match board: the published contests of every competition, archived ones included, {_description}");

        Describe(admin.MapGet($"/competitions/{{{FixturesEndpoints.CompetitionIdRouteValue}:guid}}/contests", (
                Guid competitionId, [AsParameters] ListContestsRequest request, ListContestsHandler handler, CancellationToken cancellationToken) =>
                HandleAsync(competitionId, request, handler, cancellationToken)))
            .WithName("ListCompetitionContests")
            .WithSummary("List a competition's contests")
            .WithDescription(
                $"The match board of one competition: its published contests, {_description} A competition that isn't the " +
                "organisation's is FIXTURE_COMPETITION_NOT_FOUND.")
            .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
            .ProducesErrors(MatchOperationsErrors.FixtureCompetitionNotFound);
    }

    private static RouteHandlerBuilder Describe(RouteHandlerBuilder endpoint) => endpoint
        .WithTags("Contests")
        .RequireAction(MatchOperationsActions.ContestRead)
        .ValidateRequest<ListContestsRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryValues("status", ListFixturesRequest.Statuses)
        .DocumentsQueryUuid("venueId")
        .DocumentsQueryUuid("teamId")
        .DocumentsQueryInteger("limit", 1, ListFixturesRequest.MaxLimit, ListFixturesRequest.DefaultLimit);

    private static async Task<Results<Ok<ListContestsResponse>, ProblemHttpResult>> HandleAsync(
        Guid? competitionId, ListContestsRequest request, ListContestsHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, request.ToQuery(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
