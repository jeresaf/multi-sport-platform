using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.MoveContest;

/// <summary>The moves of S11 D13 beside the start; S10's postponing and cancelling stay with the fixtures.</summary>
public enum ContestMove
{
    Delay,
    Interrupt,
    Resume,
    Suspend,
    Abandon,
    End,
    Reopen,
}

/// <summary>
/// The moves of S11 D13. The contest's row is locked first and nothing else (D14), so that two moves at once are judged one
/// after the other.
/// </summary>
public sealed class MoveContestHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary><paramref name="request"/> is null for a move without a reason: <c>resume</c> and <c>end</c>.</summary>
    public async Task<Result> HandleAsync(
        Guid contestId, ContestMove move, ChangeContestStatusRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.ContestEntityType, contestId, request?.Reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockContestAsync(context, contestId, cancellationToken);
        var contest = await context.Set<Contest>().SingleOrDefaultAsync(c => c.Id == contestId, cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return Result.Failure(MatchOperationsErrors.ContestNotFound);
        }

        // An archived competition's match may finish, but neither wait to start nor be taken back.
        var edition = move is ContestMove.Delay or ContestMove.Reopen
            ? await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken)
            : await editions.FindToFinishAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return Result.Failure(edition.Error);
        }

        if (!RowVersion.IsSatisfied(context.Entry(contest).Property<uint>(AuditColumns.Version).CurrentValue, bodyVersion: null, ifMatch))
        {
            return Result.Failure(MatchOperationsErrors.ContestConcurrencyConflict);
        }

        if (!CanMake(contest, move))
        {
            return Result.Failure(MatchOperationsErrors.ContestStatusInvalid);
        }

        var from = contest.Status;
        Make(contest, move, request, timeProvider.GetUtcNow());
        audit.Describe(metadata: new { editionId = contest.EditionId, from, to = contest.Status });

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved;
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return Result.Success();
    }

    private static bool CanMake(Contest contest, ContestMove move) => move switch
    {
        ContestMove.Delay => contest.CanChangeTo(ContestStatus.Delayed),
        ContestMove.Interrupt => contest.CanChangeTo(ContestStatus.Interrupted),
        ContestMove.Resume => contest.CanResume,
        ContestMove.Suspend => contest.CanChangeTo(ContestStatus.Suspended),
        ContestMove.Abandon => contest.CanChangeTo(ContestStatus.Abandoned),
        ContestMove.End => contest.CanChangeTo(ContestStatus.Ended),
        ContestMove.Reopen => contest.CanReopen,
        _ => throw new ArgumentOutOfRangeException(nameof(move), move, "An unknown move."),
    };

    private void Make(Contest contest, ContestMove move, ChangeContestStatusRequest? request, DateTimeOffset now)
    {
        switch (move)
        {
            case ContestMove.Resume:
                contest.Resume(actor, now);
                return;
            case ContestMove.End:
                contest.End(actor, now);
                return;
        }

        var reason = request?.Reason ?? throw new InvalidOperationException("Validate the request first.");
        switch (move)
        {
            case ContestMove.Delay:
                contest.Delay(reason, request.PublicNote, actor, now);
                break;
            case ContestMove.Interrupt:
                contest.Interrupt(reason, request.PublicNote, actor, now);
                break;
            case ContestMove.Suspend:
                contest.Suspend(reason, request.PublicNote, actor, now);
                break;
            case ContestMove.Abandon:
                contest.Abandon(reason, request.PublicNote, actor, now);
                break;
            case ContestMove.Reopen:
                contest.Reopen(reason, request.PublicNote, actor, now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(move), move, "An unknown move.");
        }
    }
}
