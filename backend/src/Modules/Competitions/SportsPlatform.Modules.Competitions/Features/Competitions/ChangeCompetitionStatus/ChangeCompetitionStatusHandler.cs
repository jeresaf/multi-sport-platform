using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ChangeCompetitionStatus;

/// <summary>
/// Moves a competition along its lifecycle (S09 D2, Q76): the status-history row and the audit entry (with the reason)
/// commit together; a move the current status doesn't allow is <c>COMPETITION_STATUS_INVALID</c>. Unarchiving brings the
/// name back among those that must differ, so it is checked again (<c>COMPETITION_NAME_TAKEN</c>, with the holder). Every
/// move holds <c>competition.competitions:&lt;tenantId&gt;</c> before the competition is read (moves are rare), so two
/// moves of one competition queue and the second is answered with the version's conflict. The version guards the move.
/// </summary>
public sealed class ChangeCompetitionStatusHandler(
    CompetitionsDbContext context,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null when saved and committed; otherwise the refusal.</summary>
    public async Task<ProblemHttpResult?> HandleAsync(
        Guid competitionId, ChangeCompetitionStatusRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A competition is changed under the request's tenant.");
        var reason = request.Reason!.Trim();
        audit.Describe(CompetitionsEndpoints.EntityType, competitionId, reason);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await CompetitionChanges.LockCompetitionsAsync(context, tenantId, cancellationToken);
        var (competition, notLoaded) = await CompetitionChanges.LoadAsync(
            context, competitionId, request.Version, ifMatch, withHistory: true, cancellationToken);
        if (competition is null)
        {
            return notLoaded!.ToProblem();
        }

        var from = competition.Status;
        var changed = competition.ChangeStatus(request.Status!.Value, reason, actor, timeProvider.GetUtcNow());
        if (changed.IsFailure)
        {
            return changed.Error.ToProblem();
        }

        if (from == CompetitionStatus.Archived
            && await CompetitionChanges.CheckNameAsync(context, competition.Variant, competition.Name, competition.Id, cancellationToken) is { } taken)
        {
            return taken;
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}
