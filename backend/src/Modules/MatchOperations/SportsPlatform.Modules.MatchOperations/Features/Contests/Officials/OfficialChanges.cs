using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;

/// <summary>What the changes to a contest's officials share (S11 D5).</summary>
public sealed class OfficialChanges(MatchOperationsDbContext context, FixtureEditions editions)
{
    /// <summary>The audit entity type of an assignment.</summary>
    public const string EntityType = "ContestOfficial";

    public static string LockKeyOf(Guid tenantId) => $"operations.officials:{tenantId}";

    /// <summary>
    /// Holds <c>operations.officials:&lt;tenantId&gt;</c> until the transaction ends, as a person's contests span editions, then
    /// answers the contest and its edition when its officials may change, or why not. The contest's row is share-locked, so it
    /// neither moves nor ends meanwhile, and not tracked: its version isn't its officials'.
    /// </summary>
    public async Task<(Contest? Contest, EditionStructureView? Edition, ProblemHttpResult? Refusal)> LockAsync(
        Guid tenantId, Guid contestId, CancellationToken cancellationToken)
    {
        var key = LockKeyOf(tenantId);
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        var contest = await context.Set<Contest>()
            .FromSql($"SELECT *, xmin FROM operations.contests WHERE id = {contestId} FOR SHARE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return (null, null, MatchOperationsErrors.ContestNotFound.ToProblem());
        }

        var edition = await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return (null, null, edition.Error.ToProblem());
        }

        return contest.CanChangeOfficials
            ? (contest, edition.Value, null)
            : (null, null, MatchOperationsErrors.ContestStatusInvalid.ToProblem());
    }
}
