using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;

/// <summary>
/// Moves an edition along its lifecycle (S09 D4): open registration, close it, start, cancel. A move the edition's status (or,
/// for opening, its entry mode) doesn't allow is <c>EDITION_STATUS_INVALID</c>. The first move out of <c>DRAFT</c> freezes
/// the rules as version 1 and publishes <c>EditionRulesFrozen.V1</c> in the same transaction (D6); cancelling publishes
/// <c>EditionCancelled.V1</c> in the transaction of the move, after a draft's freeze (S10 D3). An archived
/// competition's editions don't move (<c>COMPETITION_ARCHIVED</c>), checked under a share lock on its row. Cancelling
/// frees a place of <c>MAX_ACTIVE_EDITIONS</c> and takes no lock: a create counting at the same time sees it or not. The
/// version guards the move.
/// </summary>
public sealed class ChangeEditionStatusHandler(
    CompetitionsDbContext context,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public Task<ProblemHttpResult?> OpenRegistrationAsync(
        Guid competitionId, Guid editionId, ChangeEditionRegistrationRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        audit.Describe(EditionsEndpoints.EntityType, editionId);
        return EditionChanges.ChangeAsync(
            context, competitionId, editionId, request?.Version, ifMatch,
            edition => edition.OpenRegistration(actor, timeProvider.GetUtcNow()), cancellationToken);
    }

    public Task<ProblemHttpResult?> CloseRegistrationAsync(
        Guid competitionId, Guid editionId, ChangeEditionRegistrationRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        audit.Describe(EditionsEndpoints.EntityType, editionId);
        return EditionChanges.ChangeAsync(
            context, competitionId, editionId, request?.Version, ifMatch,
            edition => edition.CloseRegistration(actor, timeProvider.GetUtcNow()), cancellationToken);
    }

    /// <summary>
    /// <c>edition.start</c> (S09 D4): with the edition locked for update, so a registration change (which share-locks it)
    /// and a structure move (which locks it for update) wait, the approved entrants are counted and the edition moves to
    /// <c>IN_PROGRESS</c>, or answers <c>EDITION_NOT_READY</c> with what is <c>missing</c>.
    /// </summary>
    public async Task<ProblemHttpResult?> StartAsync(
        Guid competitionId, Guid editionId, StartEditionRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        audit.Describe(EditionsEndpoints.EntityType, editionId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (variant is null)
        {
            return competitionRefusal;
        }

        var edition = await context.Set<Edition>()
            .FromSql($"SELECT *, xmin FROM competition.editions WHERE id = {editionId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (edition is null || edition.CompetitionId != competitionId)
        {
            return CompetitionsErrors.EditionNotFound.ToProblem();
        }

        if (!RowVersion.IsSatisfied(context.Entry(edition).Property<uint>(AuditColumns.Version).CurrentValue, request?.Version, ifMatch))
        {
            return CompetitionsErrors.EditionConcurrencyConflict.ToProblem();
        }

        var entrants = await context.Set<Registration>()
            .CountAsync(r => r.EditionId == editionId && r.Status == RegistrationStatus.Approved, cancellationToken);
        var started = edition.Start(entrants, actor, timeProvider.GetUtcNow());
        if (started.IsFailure)
        {
            var problem = started.Error.ToProblem();
            if (started.Error.Code == CompetitionsErrors.EditionNotReady.Code)
            {
                problem.ProblemDetails.Extensions[EditionNotReadyProblem.MissingExtension] = edition.MissingToStart(entrants);
            }

            return problem;
        }

        var saved = await EditionChanges.SaveRulesChangeAsync(context, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    public Task<ProblemHttpResult?> CancelAsync(
        Guid competitionId, Guid editionId, CancelEditionRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        audit.Describe(EditionsEndpoints.EntityType, editionId, reason);
        return EditionChanges.ChangeAsync(
            context, competitionId, editionId, request.Version, ifMatch,
            edition => edition.Cancel(reason, actor, timeProvider.GetUtcNow()), cancellationToken);
    }
}
