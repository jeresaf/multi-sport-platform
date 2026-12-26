using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// <c>stage.publish</c>'s optional body (owner, S09-T5b plan): <c>drawId</c>, when sent, must be the structure's current
/// draw (<c>STAGE_DRAW_NOT_CURRENT</c> otherwise), so a structure drawn again since it was read isn't published unseen.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishStructureRequest(Guid? DrawId = null);

/// <summary>Why a published structure is reopened (<c>stage.reopen</c>, audit <c>REQUIRED_WITH_REASON</c>): kept permanently.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReopenStructureRequest(string? Reason);

public sealed class PublishStructureRequestValidator : AbstractValidator<PublishStructureRequest>;

/// <summary>A reason of 1–500 characters after trimming.</summary>
public sealed class ReopenStructureRequestValidator : AbstractValidator<ReopenStructureRequest>
{
    public ReopenStructureRequestValidator() => RuleFor(request => request.Reason).ReasonText("reason");
}

/// <summary>
/// <c>stage.publish</c> and <c>stage.reopen</c> (S09 D13, D22): under <c>competition.structure:&lt;tenantId&gt;</c>, a share
/// lock on the competition (an archived one's structure doesn't move) and the edition locked for update, as the draw.
/// Publish reads the approved registrations under a share lock, so a registration change waits for it and the staleness it
/// checked holds when it commits. Publishing a draft's rules freezes them as version 1 (D6), which publishes
/// <c>EditionRulesFrozen.V1</c> before <c>StageStructurePublished.V1</c>. Neither takes a version: the lock serialises
/// structure moves, and publish's <c>drawId</c> names what was read. Reopen takes the lock of
/// <see cref="IStructureUsage"/> instead (S10 D15), so nothing is published from the structure meanwhile; the edition's row
/// queues it behind draws and publishes, and no command holds two of these keys.
/// </summary>
public sealed class PublishStructureHandler(
    CompetitionsDbContext context,
    IRulesSnapshots snapshots,
    IStructureUsage usage,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public Task<ProblemHttpResult?> PublishAsync(
        Guid competitionId, Guid editionId, PublishStructureRequest? request, CancellationToken cancellationToken)
    {
        audit.Describe(EditionsEndpoints.EntityType, editionId);
        return ChangeAsync(competitionId, editionId, LockStructureAsync, async edition =>
        {
            if (edition.Status == EditionStatus.Cancelled)
            {
                return CompetitionsErrors.EditionStatusInvalid.ToProblem();
            }

            if (edition.StructureStatus != StructureStatus.Draft)
            {
                return CompetitionsErrors.StageStructureStatusInvalid.ToProblem(
                    edition.StructureStatus == StructureStatus.Published
                        ? "The structure is already published."
                        : "There is no structure to publish: run the draw first.");
            }

            if (request?.DrawId is { } drawId && drawId != edition.CurrentDrawId)
            {
                return CompetitionsErrors.StageDrawNotCurrent.ToProblem();
            }

            var draw = await context.Set<Draw>().AsNoTracking().SingleAsync(d => d.Id == edition.CurrentDrawId, cancellationToken);
            var entrants = await context.Set<Registration>()
                .FromSql($"SELECT *, xmin FROM competition.registrations WHERE edition_id = {editionId} AND status = 'APPROVED' FOR SHARE")
                .AsNoTracking()
                .Select(r => r.Id)
                .ToListAsync(cancellationToken);
            var stale = DrawStaleness.Of(edition.StructureStatus, draw, entrants, snapshots.Read(edition.RulesCanonicalJson));
            var published = edition.PublishStructure(draw, stale, actor, timeProvider.GetUtcNow());
            if (published.IsFailure)
            {
                if (published.Error.Code != CompetitionsErrors.StageDrawStale.Code)
                {
                    return published.Error.ToProblem();
                }

                var problem = published.Error.ToProblem();
                problem.ProblemDetails.Extensions[StructureStaleProblem.ReasonsExtension] = stale;
                return problem;
            }

            audit.Describe(metadata: new { drawId = draw.Id, outputHash = draw.OutputHash, rulesVersion = edition.CurrentRulesVersion });
            return null;
        }, cancellationToken);
    }

    public Task<ProblemHttpResult?> ReopenAsync(
        Guid competitionId, Guid editionId, ReopenStructureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        audit.Describe(EditionsEndpoints.EntityType, editionId, reason);
        return ChangeAsync(competitionId, editionId, LockUsageAsync, async edition =>
        {
            // Nothing is reopened for a cancelled edition or an unpublished structure: the edition says so below.
            if (edition is { Status: not EditionStatus.Cancelled, StructureStatus: StructureStatus.Published }
                && await usage.IsInUseAsync(editionId, cancellationToken))
            {
                return CompetitionsErrors.StageStructureInUse.ToProblem();
            }

            var reopened = edition.ReopenStructure(reason, actor, timeProvider.GetUtcNow());
            if (reopened.IsFailure)
            {
                return reopened.Error.ToProblem();
            }

            audit.Describe(metadata: new { drawId = edition.CurrentDrawId });
            return null;
        }, cancellationToken);
    }

    private Task LockStructureAsync(Guid tenantId, CancellationToken cancellationToken) =>
        RunDrawHandler.LockStructureAsync(context, tenantId, cancellationToken);

    private async Task LockUsageAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var key = usage.LockKeyOf(tenantId);
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    private async Task<ProblemHttpResult?> ChangeAsync(
        Guid competitionId,
        Guid editionId,
        Func<Guid, CancellationToken, Task> takeLock,
        Func<Edition, Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A structure moves under the request's tenant.");
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await takeLock(tenantId, cancellationToken);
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

        if (await change(edition) is { } refusal)
        {
            return refusal;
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
}
