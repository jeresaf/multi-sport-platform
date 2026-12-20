using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;

/// <summary>
/// The optional body of submitting, approving and locking a roster (S09 D9): <c>version</c>, when sent, must be the
/// roster's current one (or <c>If-Match</c>).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RosterMoveRequest(uint? Version = null);

/// <summary>
/// Why a submitted roster goes back to the team (<c>notes</c>, audit <c>REQUIRED_WITH_REASON</c>): kept permanently in its
/// history and the audit trail and not redacted, so no personal data.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReturnRosterRequest(string? Notes, uint? Version = null);

/// <summary>Why a locked roster is reopened (audit <c>REQUIRED_WITH_REASON</c>; kept permanently, no personal data).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReopenRosterRequest(string? Reason, uint? Version = null);

public sealed class RosterMoveRequestValidator : AbstractValidator<RosterMoveRequest>;

/// <summary>Notes of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class ReturnRosterRequestValidator : AbstractValidator<ReturnRosterRequest>
{
    public ReturnRosterRequestValidator() => RuleFor(request => request.Notes).ReasonText("notes");
}

/// <summary>A reason of 1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> otherwise).</summary>
public sealed class ReopenRosterRequestValidator : AbstractValidator<ReopenRosterRequest>
{
    public ReopenRosterRequestValidator() => RuleFor(request => request.Reason).ReasonText("reason");
}

internal static class RosterReasonRules
{
    public static void ReasonText<T>(this IRuleBuilderInitial<T, string?> rule, string field) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(text => !string.IsNullOrWhiteSpace(text))
            .WithMessage($"'{field}' must not be empty.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code)
            .Must(text => text!.Trim().Length <= Roster.ReasonMaxLength)
            .WithMessage($"'{field}' must be at most {Roster.ReasonMaxLength} characters.")
            .WithErrorCode(CommonErrors.ReasonRequired.Code);
}

/// <summary>
/// The roster's lifecycle (S09 D9; S09-T4a2): submit (through either door), approve, return, lock and reopen (the
/// competition's). Each takes <c>If-Match</c> or <c>version</c>, holds the locks entry changes take, and refuses as they
/// do a cancelled edition, an archived competition and a removed entrant.
/// </summary>
public sealed class RosterLifecycleHandler(
    CompetitionsDbContext context,
    ITeamDirectory teams,
    IRulesSnapshots snapshots,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>
    /// <c>DRAFT | REOPENED → SUBMITTED</c>, on to <c>APPROVED</c> when the edition's current rules don't require approval;
    /// fewer active entries than <c>roster.min</c> is <c>ROSTER_TOO_SMALL</c>. Records the rules version checked against.
    /// </summary>
    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> SubmitAsync(
        RosterRoute route, RosterMoveRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(route, request?.Version, ifMatch, null, (edition, roster) =>
        {
            var limits = snapshots.Read(edition.RulesCanonicalJson).Values.Roster;
            return roster.Submit(limits.Min, limits.RequiresApproval, edition.CurrentRulesVersion, actor, timeProvider.GetUtcNow());
        }, cancellationToken);

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> ApproveAsync(
        RosterRoute route, RosterMoveRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(route, request?.Version, ifMatch, null, (_, roster) => roster.Approve(actor, timeProvider.GetUtcNow()), cancellationToken);

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> ReturnAsync(
        RosterRoute route, ReturnRosterRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var notes = request.Notes!.Trim();
        return ChangeAsync(route, request.Version, ifMatch, notes, (_, roster) => roster.Return(notes, actor, timeProvider.GetUtcNow()), cancellationToken);
    }

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> LockAsync(
        RosterRoute route, RosterMoveRequest? request, IfMatch ifMatch, CancellationToken cancellationToken) =>
        ChangeAsync(route, request?.Version, ifMatch, null, (edition, roster) => roster.Lock(edition, actor, timeProvider.GetUtcNow()), cancellationToken);

    public Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> ReopenAsync(
        RosterRoute route, ReopenRosterRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        return ChangeAsync(route, request.Version, ifMatch, reason, (_, roster) => roster.Reopen(reason, actor, timeProvider.GetUtcNow()), cancellationToken);
    }

    /// <summary>
    /// Under the rosters lock: locates and loads the roster as entry changes do, checks its version, applies
    /// <paramref name="move"/> and saves. The location when saved and committed; otherwise the refusal.
    /// </summary>
    private async Task<(RosterLocation? Location, ProblemHttpResult? Refusal)> ChangeAsync(
        RosterRoute route,
        uint? version,
        IfMatch ifMatch,
        string? reason,
        Func<Edition, Roster, Result> move,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A roster changes under the request's tenant.");

        // Described before anything can refuse, so a refused move is audited.
        audit.Describe(RostersEndpoints.EntityType, route.RosterId, reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        var (location, notFound) = await RosterChanges.LocateAsync(context, teams, route, cancellationToken);
        if (location is null)
        {
            return (null, notFound);
        }

        var (edition, roster, refusal) = await RosterChanges.LoadForChangeAsync(context, location, cancellationToken);
        if (roster is null)
        {
            return (null, refusal);
        }

        if (!RowVersion.IsSatisfied(context.Entry(roster).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch))
        {
            return (null, CompetitionsErrors.RosterConcurrencyConflict.ToProblem());
        }

        var moved = move(edition!, roster);
        if (moved.IsFailure)
        {
            return (null, moved.Error.ToProblem());
        }

        var saved = await RosterChanges.SaveAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return (null, saved.Error.ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (location, null);
    }
}
