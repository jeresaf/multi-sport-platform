using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>A side locked for a change: its lineup is tracked, and null until the first save.</summary>
public sealed record LockedSide(
    Contest Contest, ContestParticipant Participant, Guid TeamId, ContestLineup? Lineup, IReadOnlyList<EditionRulesView> RulesVersions);

/// <summary>What every change of a lineup does first (S11 D8, D14).</summary>
public sealed class LineupChanges(MatchOperationsDbContext context, FixtureEditions editions)
{
    /// <summary>
    /// Locks the contest's row, which every change of its lineups and its start take first, and refuses a contest whose lineups
    /// can't change or a side without a team. Call it in the command's transaction.
    /// </summary>
    public async Task<Result<LockedSide>> LockAsync(Guid contestId, ContestSide side, CancellationToken cancellationToken)
    {
        var contest = await context.Set<Contest>()
            .FromSql($"SELECT *, xmin FROM operations.contests WHERE id = {contestId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (contest is null || contest.Publication != FixturePublication.Published)
        {
            return MatchOperationsErrors.ContestNotFound;
        }

        var edition = await editions.FindForChangeAsync(contest.CompetitionId, contest.EditionId, cancellationToken);
        if (edition.IsFailure)
        {
            return edition.Error;
        }

        if (!contest.CanChangeLineups)
        {
            return MatchOperationsErrors.ContestStatusInvalid;
        }

        var participant = await context.Set<ContestParticipant>().AsNoTracking()
            .SingleAsync(p => p.ContestId == contestId && p.Side == side, cancellationToken);
        if (participant.TeamId is not { } teamId)
        {
            return MatchOperationsErrors.LineupTeamUndecided;
        }

        var lineup = await context.Set<ContestLineup>().Include(l => l.Players).Include(l => l.Staff).AsSplitQuery()
            .SingleOrDefaultAsync(l => l.ContestId == contestId && l.Side == side, cancellationToken);
        return Result.Success(new LockedSide(contest, participant, teamId, lineup, edition.Value.RulesVersions));
    }

    /// <summary>
    /// Whether the caller names the lineup as it is. Once there is one, a change says which one it is about: nobody overwrites or
    /// approves a selection they haven't seen by accident (D8). "*" says whatever is there.
    /// </summary>
    public bool IsCurrent(ContestLineup? lineup, uint? version, IfMatch ifMatch)
    {
        ArgumentNullException.ThrowIfNull(ifMatch);
        var current = lineup is null ? ContestLineupResponse.UnsavedVersion : context.Entry(lineup).Property<uint>(AuditColumns.Version).CurrentValue;
        return RowVersion.IsSatisfied(current, version, ifMatch) && (lineup is null || version is not null || ifMatch.IsPresent);
    }
}
