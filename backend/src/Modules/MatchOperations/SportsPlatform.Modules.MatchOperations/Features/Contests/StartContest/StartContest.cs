using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.GetContest;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.StartContest;

/// <summary><c>CONTEST_NOT_READY</c>: every check, the failing ones with what is missing.</summary>
public sealed class ContestNotReadyProblem : ProblemDetails
{
    public const string ReadinessExtension = "readiness";

    [PersonalData(PersonalDataClass.Internal)]
    public ContestReadinessResponse? Readiness { get; init; }
}

/// <summary>
/// <c>contest.start</c> (S11 D12). The contest's row is locked first and nothing else (D14): lineups, officials, overrides and
/// S10's commands take it too, so what is judged here is what it starts with, and it can't be cancelled at the same time.
/// </summary>
public sealed class StartContestHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    ContestReadiness readiness,
    LineupTeam team,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null once started.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(Guid contestId, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.ContestEntityType, contestId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockContestAsync(context, contestId, cancellationToken);
        var contest = await context.Set<Contest>().SingleOrDefaultAsync(c => c.Id == contestId, cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return MatchOperationsErrors.ContestNotFound.ToProblem();
        }

        var edition = await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return edition.Error.ToProblem();
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return MatchOperationsErrors.ContestConcurrencyConflict.ToProblem();
        }

        if (!contest.CanStart)
        {
            return MatchOperationsErrors.ContestStatusInvalid.ToProblem();
        }

        var now = timeProvider.GetUtcNow();
        if (contest.IsBeforeItsDay(now))
        {
            return MatchOperationsErrors.ContestStartTooEarly.ToProblem();
        }

        var rules = ContestRulesVersion.For(edition.Value.RulesVersions, contest, now);
        var ready = await readiness.AtStartAsync(contest, rules, cancellationToken);
        if (!ready.Ready)
        {
            var problem = MatchOperationsErrors.ContestNotReady.ToProblem();
            problem.ProblemDetails.Extensions[ContestNotReadyProblem.ReadinessExtension] = ready;
            return problem;
        }

        // One that isn't approved, its check overridden, stays as it is and is never read as the lineup played (D8).
        var lineups = await context.Set<ContestLineup>().Include(l => l.Players)
            .Where(l => l.ContestId == contestId && l.Status == LineupStatus.Approved).OrderBy(l => l.Side).ToListAsync(cancellationToken);
        foreach (var lineup in lineups)
        {
            lineup.Lock(await team.EntriesAsync(contest, lineup.TeamId, cancellationToken), actor, now);
        }

        var coverage = CoverageOf(rules.Snapshot.Values.Contest.CoverageDefault, lineups.Count);
        var from = contest.Status;
        contest.Start(rules.Version, coverage, actor, now);
        audit.Describe(metadata: new
        {
            from,
            to = contest.Status,
            rulesVersion = rules.Version,
            coverage,
            lockedLineups = lineups.Select(l => l.Side).ToList(),
            overridden = ready.Checks.Where(c => c.Status == ContestCheckStatus.Overridden).Select(c => c.Check).ToList(),
        });

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    /// <summary>The rules' coverage, or <c>BASIC</c> when it needs lineups and a side has none (D11): events then name nobody.</summary>
    public static CoverageLevel CoverageOf(CoverageLevel byRules, int approvedLineups) =>
        byRules > CoverageLevel.Basic && approvedLineups < 2 ? CoverageLevel.Basic : byRules;
}

/// <summary><c>POST /api/admin/v1/contests/{contestId}/start</c>.</summary>
internal static class StartContestEndpoint
{
    public static void Map(IEndpointRouteBuilder contest) => contest
        .MapPost("/start", HandleAsync)
        .WithName("StartContest")
        .WithSummary("Start a contest")
        .WithDescription(
            "NOT_STARTED or DELAYED → LIVE, on the contest's own day or later (409 CONTEST_START_TOO_EARLY). Each readiness check must " +
            "have passed or be overridden: 409 CONTEST_NOT_READY answers `readiness` as GET does, judged by the rules in force now. " +
            "Locks the approved lineups for good and fixes `startedAt`, `rulesVersion` and `coverage`: the rules' own, or BASIC when " +
            "that is lower and a side has no approved lineup. Any other status is CONTEST_STATUS_INVALID. An archived competition " +
            "(FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) start nothing. Send `If-Match` " +
            "from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the contest changed since. Answers the contest as GET does.")
        .RequireAction(MatchOperationsActions.ContestStart)
        .ScopedBy(AssignmentScope.Contest, ContestsEndpoints.ContestIdRouteValue)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestConcurrencyConflict,
            MatchOperationsErrors.ContestStatusInvalid, MatchOperationsErrors.ContestStartTooEarly, MatchOperationsErrors.ContestNotReady)
        .ProducesProblem<ContestNotReadyProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Ok<ContestResponse>, ProblemHttpResult>> HandleAsync(
        Guid contestId, StartContestHandler handler, GetContestHandler read, HttpContext httpContext, CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await handler.HandleAsync(contestId, ifMatch, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // Committed: a client hanging up now changes nothing.
        var started = await read.HandleAsync(contestId, CancellationToken.None);
        started.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(started.Value);
    }
}
