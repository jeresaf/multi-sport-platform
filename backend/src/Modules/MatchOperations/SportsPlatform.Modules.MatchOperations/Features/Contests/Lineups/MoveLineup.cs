using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;

/// <summary>Submits a lineup; <c>shortConfirmed</c> says that a team short of starters is meant to be (Q97).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitLineupRequest(bool ShortConfirmed = false, uint? Version = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApproveLineupRequest(uint? Version = null);

/// <summary>Why a lineup goes back to draft: kept permanently, so it must not contain personal data.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReturnLineupRequest(string? Reason = null, uint? Version = null);

/// <summary>Nothing beyond the types to check.</summary>
public sealed class SubmitLineupRequestValidator : AbstractValidator<SubmitLineupRequest>;

/// <summary>Nothing beyond the types to check.</summary>
public sealed class ApproveLineupRequestValidator : AbstractValidator<ApproveLineupRequest>;

public sealed class ReturnLineupRequestValidator : AbstractValidator<ReturnLineupRequest>
{
    public ReturnLineupRequestValidator() => RuleFor(request => request.Reason).ChangeReason();
}

/// <summary>
/// <c>lineup.submit</c>, <c>lineup.approve</c> and <c>lineup.return</c> (S11 D8), under the contest's row lock (D14). Submitting and
/// approving check the whole lineup on the contest's day, as it is then, and answer every problem at once.
/// </summary>
public sealed class MoveLineupHandler(
    MatchOperationsDbContext context,
    LineupChanges changes,
    LineupTeam team,
    GetLineupHandler read,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> SubmitAsync(
        Guid contestId, ContestSide side, SubmitLineupRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        MoveAsync(contestId, side, request?.Version, ifMatch, reason: null, [LineupStatus.Draft], async (locked, lineup) =>
        {
            var check = await team.CheckAsync(locked.Contest, lineup, locked.RulesVersions, cancellationToken);
            var isShort = check.Problems.Any(IsShort);
            var confirmed = request?.ShortConfirmed == true;
            if (check.Problems.Any(p => !confirmed || !IsShort(p)))
            {
                return Invalid(check.Problems);
            }

            lineup.Submit(check.EntryIds, check.RequiresApproval, check.RulesVersion, isShort, actor, timeProvider.GetUtcNow());
            return null;
        }, cancellationToken);

    public Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> ApproveAsync(
        Guid contestId, ContestSide side, ApproveLineupRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        MoveAsync(contestId, side, request?.Version, ifMatch, reason: null, [LineupStatus.Submitted], async (locked, lineup) =>
        {
            // A short team the submitter confirmed isn't among them; one short since then is.
            var check = await team.CheckAsync(locked.Contest, lineup, locked.RulesVersions, cancellationToken);
            if (check.Problems.Count > 0)
            {
                return Invalid(check.Problems);
            }

            lineup.Approve(check.EntryIds, check.RulesVersion, actor, timeProvider.GetUtcNow());
            return null;
        }, cancellationToken);

    public Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> ReturnAsync(
        Guid contestId, ContestSide side, ReturnLineupRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return MoveAsync(contestId, side, request.Version, ifMatch, request.Reason, [LineupStatus.Submitted, LineupStatus.Approved], (_, lineup) =>
        {
            lineup.Return(request.Reason!, actor, timeProvider.GetUtcNow());
            return Task.FromResult<ProblemHttpResult?>(null);
        }, cancellationToken);
    }

    private async Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> MoveAsync(
        Guid contestId,
        ContestSide side,
        uint? version,
        IfMatch ifMatch,
        string? reason,
        IReadOnlyList<LineupStatus> from,
        Func<LockedSide, ContestLineup, Task<ProblemHttpResult?>> move,
        CancellationToken cancellationToken)
    {
        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(SaveLineupHandler.EntityType, null, reason, new { contestId, side });
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var locked = await changes.LockAsync(contestId, side, cancellationToken);
        if (locked.IsFailure)
        {
            return (null, locked.Error.ToProblem());
        }

        var lineup = locked.Value.Lineup;
        audit.Describe(SaveLineupHandler.EntityType, lineup?.Id, reason, new { contestId, side, teamId = locked.Value.TeamId, revision = lineup?.Revision });
        if (!changes.IsCurrent(lineup, version, ifMatch))
        {
            return (null, MatchOperationsErrors.LineupConcurrencyConflict.ToProblem());
        }

        // Nobody saved one, or it is elsewhere.
        if (lineup is null || !from.Contains(lineup.Status))
        {
            return (null, MatchOperationsErrors.LineupStatusInvalid.ToProblem());
        }

        var was = lineup.Status;
        if (await move(locked.Value, lineup) is { } refusal)
        {
            return (null, refusal);
        }

        audit.Describe(metadata: new
        {
            contestId,
            side,
            teamId = locked.Value.TeamId,
            revision = lineup.Revision,
            fromStatus = was,
            toStatus = lineup.Status,
            rulesVersion = lineup.RulesVersion,
            shortConfirmed = lineup.ShortConfirmed,
        });
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (
            await read.DescribeAsync(locked.Value.Contest, locked.Value.Participant, lineup, locked.Value.RulesVersions, CancellationToken.None),
            null);
    }

    private static bool IsShort(LineupProblem problem) => problem.Code == MatchOperationsErrors.LineupShort.Code;

    private static ProblemHttpResult Invalid(IReadOnlyList<LineupProblem> problems)
    {
        var problem = MatchOperationsErrors.LineupInvalid.ToProblem();
        problem.ProblemDetails.Extensions[ProblemFields.Errors] = problems.Select(p => new FieldError(p.Field, p.Code)).ToList();
        return problem;
    }
}
