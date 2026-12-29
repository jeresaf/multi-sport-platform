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

/// <summary>
/// The whole selection an approved lineup has from now on, and why: the reason is kept permanently, so it must not contain
/// personal data. <c>shortConfirmed</c> is as for a submission.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LateLineupChangeRequest(
    string? Reason = null,
    IReadOnlyList<LineupPlayerRequest>? Starters = null,
    IReadOnlyList<LineupPlayerRequest>? Bench = null,
    IReadOnlyList<LineupStaffRequest>? Staff = null,
    bool ShortConfirmed = false,
    uint? Version = null) : ILineupSelectionRequest;

public sealed class LateLineupChangeRequestValidator : AbstractValidator<LateLineupChangeRequest>
{
    public LateLineupChangeRequestValidator()
    {
        Include(new LineupSelectionRequestValidator());
        RuleFor(request => request.Reason).ChangeReason();
    }
}

/// <summary>Nothing beyond the types to check.</summary>
public sealed class SubmitLineupRequestValidator : AbstractValidator<SubmitLineupRequest>;

/// <summary>Nothing beyond the types to check.</summary>
public sealed class ApproveLineupRequestValidator : AbstractValidator<ApproveLineupRequest>;

public sealed class ReturnLineupRequestValidator : AbstractValidator<ReturnLineupRequest>
{
    public ReturnLineupRequestValidator() => RuleFor(request => request.Reason).ChangeReason();
}

/// <summary>
/// <c>lineup.submit</c>, <c>lineup.approve</c>, <c>lineup.return</c> and <c>lineup.late_change</c> (S11 D8), under the contest's row
/// lock (D14). All but a return check the whole lineup on the contest's day, as it is then, and answer every problem at once.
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
            if (!Passes(check, request?.ShortConfirmed == true))
            {
                return Invalid(check.Problems);
            }

            lineup.Submit(check.EntryIds, check.RequiresApproval, check.RulesVersion, check.Problems.Any(IsShort), actor, timeProvider.GetUtcNow());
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

    public Task<(ContestLineupResponse? Lineup, ProblemHttpResult? Refusal)> ChangeLateAsync(
        Guid contestId, ContestSide side, LateLineupChangeRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return MoveAsync(contestId, side, request.Version, ifMatch, request.Reason, [LineupStatus.Approved], async (locked, lineup) =>
        {
            // The check names whoever isn't on the roster, so their entry is only looked up once there are no problems.
            var asked = Selection(_ => Guid.Empty);
            var check = await team.CheckAsync(locked.Contest, locked.TeamId, asked, locked.RulesVersions, cancellationToken);
            if (!Passes(check, request.ShortConfirmed))
            {
                return Invalid(check.Problems);
            }

            lineup.ChangeLate(
                Selection(person => check.EntryIds[person]), check.RulesVersion, check.Problems.Any(IsShort), request.Reason!, actor, timeProvider.GetUtcNow());
            return null;
        }, cancellationToken);

        LineupSelection Selection(Func<Guid, Guid> entryOf) => new(
            Players(request.Starters!, entryOf),
            Players(request.Bench!, entryOf),
            [.. request.Staff!.Select(s => new SelectedStaff(s.PersonId!.Value, s.Role!))]);

        static List<SelectedPlayer> Players(IReadOnlyList<LineupPlayerRequest> players, Func<Guid, Guid> entryOf) =>
            [.. players.Select(p => new SelectedPlayer(p.PersonId!.Value, entryOf(p.PersonId.Value), p.ShirtNumber, p.Position, p.SpecialRoles ?? []))];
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

        var (was, wasRevision) = (lineup.Status, lineup.Revision);
        if (await move(locked.Value, lineup) is { } refusal)
        {
            return (null, refusal);
        }

        audit.Describe(metadata: new
        {
            contestId,
            side,
            teamId = locked.Value.TeamId,
            fromRevision = wasRevision,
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

    /// <summary>No problems, or only that the team is short and whoever sends it says so (Q97).</summary>
    private static bool Passes(LineupChecked check, bool shortConfirmed) => check.Problems.All(p => shortConfirmed && IsShort(p));

    private static bool IsShort(LineupProblem problem) => problem.Code == MatchOperationsErrors.LineupShort.Code;

    private static ProblemHttpResult Invalid(IReadOnlyList<LineupProblem> problems)
    {
        var problem = MatchOperationsErrors.LineupInvalid.ToProblem();
        problem.ProblemDetails.Extensions[ProblemFields.Errors] = problems.Select(p => new FieldError(p.Field, p.Code)).ToList();
        return problem;
    }
}
