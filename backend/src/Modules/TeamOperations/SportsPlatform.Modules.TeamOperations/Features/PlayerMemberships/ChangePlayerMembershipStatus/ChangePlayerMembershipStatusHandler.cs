using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ChangePlayerMembershipStatus;

/// <summary>
/// Suspends, reinstates and ends a membership (S08 D5): the status-history row and the audit entry commit together. A
/// membership of another team is not found under this team's route (D12); a move the status doesn't allow is
/// <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>; the version guards the change (<c>PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT</c>).
/// None of them takes the memberships lock (D22, owner S08-T1b): a suspended member keeps the membership's days and
/// shirt number, so none of the three takes a place or a number another request could want.
/// </summary>
public sealed class ChangePlayerMembershipStatusHandler(
    TeamOperationsDbContext context,
    TenantToday tenantToday,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null when saved; otherwise the refusal.</summary>
    public Task<ProblemHttpResult?> SuspendAsync(
        Guid teamId, Guid membershipId, SuspendPlayerMembershipRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        audit.Describe(PlayerMembershipsEndpoints.EntityType, membershipId, reason);
        return ChangeAsync(
            teamId, membershipId, request.Version, ifMatch,
            (membership, now) => Task.FromResult(Refusal(membership.Suspend(reason, actor, now))),
            cancellationToken);
    }

    /// <inheritdoc cref="SuspendAsync"/>
    public Task<ProblemHttpResult?> ReinstateAsync(
        Guid teamId, Guid membershipId, ReinstatePlayerMembershipRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim();
        audit.Describe(PlayerMembershipsEndpoints.EntityType, membershipId, reason);
        return ChangeAsync(
            teamId, membershipId, request?.Version, ifMatch,
            (membership, now) => Task.FromResult(Refusal(membership.Reinstate(reason, actor, now))),
            cancellationToken);
    }

    /// <summary>
    /// Ends the membership on <c>endDate</c>, or voids an ended one with <c>ADDED_IN_ERROR</c> (keeping its last day) (the tenant's today when left out): a day after today, or before the
    /// membership's start, is <c>PLAYER_MEMBERSHIP_DATES_INVALID</c> on <c>endDate</c>. The end reason and date are the
    /// audit entry's metadata, the note its reason.
    /// </summary>
    public Task<ProblemHttpResult?> EndAsync(
        Guid teamId, Guid membershipId, EndPlayerMembershipRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var endReason = request.EndReason!.Value;
        audit.Describe(PlayerMembershipsEndpoints.EntityType, membershipId, note);
        return ChangeAsync(
            teamId, membershipId, request.Version, ifMatch,
            async (membership, now) =>
            {
                // The move is checked before the date: an ended membership is STATUS_INVALID whatever the date (review #149
                // R2), unless the request voids it (R5): it keeps its last day, so another endDate is DATES_INVALID.
                if (!membership.IsOpen)
                {
                    if (endReason != MembershipEndReason.AddedInError)
                    {
                        return TeamOperationsErrors.PlayerMembershipStatusInvalid.ToProblem();
                    }

                    if (request.EndDate is { } sent && sent != membership.EndDate)
                    {
                        return new FieldRefusal(TeamOperationsErrors.PlayerMembershipDatesInvalid, "endDate").ToProblem();
                    }

                    var voided = membership.Void(note, actor, now);
                    if (voided.IsFailure)
                    {
                        return voided.Error.ToProblem();
                    }

                    audit.Describe(metadata: new MembershipEndAuditMetadata(endReason, membership.EndDate!.Value));
                    return null;
                }

                var today = await tenantToday.GetAsync(cancellationToken);
                var endDate = request.EndDate ?? today;
                if (endDate > today)
                {
                    return new FieldRefusal(TeamOperationsErrors.PlayerMembershipDatesInvalid, "endDate").ToProblem();
                }

                var ended = membership.End(new MembershipEnding(endDate, endReason, note), actor, now);
                if (ended.IsFailure)
                {
                    return ended.Error.Code == TeamOperationsErrors.PlayerMembershipDatesInvalid.Code
                        ? new FieldRefusal(ended.Error, "endDate").ToProblem()
                        : ended.Error.ToProblem();
                }

                audit.Describe(metadata: new MembershipEndAuditMetadata(endReason, endDate));
                return null;
            },
            cancellationToken);
    }

    private static ProblemHttpResult? Refusal(Result result) => result.IsFailure ? result.Error.ToProblem() : null;

    private async Task<ProblemHttpResult?> ChangeAsync(
        Guid teamId,
        Guid membershipId,
        uint? version,
        IfMatch ifMatch,
        Func<PlayerMembership, DateTimeOffset, Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ifMatch);
        var membership = await context.Set<PlayerMembership>()
            .Include(m => m.StatusHistory)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.TeamId == teamId, cancellationToken);
        if (membership is null)
        {
            return TeamOperationsErrors.PlayerMembershipNotFound.ToProblem();
        }

        if (!RowVersion.IsSatisfied(context.Entry(membership).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch))
        {
            return TeamOperationsErrors.PlayerMembershipConcurrencyConflict.ToProblem();
        }

        if (await change(membership, timeProvider.GetUtcNow()) is { } refusal)
        {
            return refusal;
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        return saved.IsFailure ? saved.Error.ToProblem() : null;
    }
}
