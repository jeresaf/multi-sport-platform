using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Infrastructure.Configurations;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Editions.CreateEdition;

/// <summary>
/// Creates a <c>DRAFT</c> edition of a competition (S09 D3–D5). The competition must be <c>ACTIVE</c>
/// (<c>COMPETITION_UNAVAILABLE</c> when inactive or archived), the dates must fit together (<c>EDITION_DATES_INVALID</c>)
/// and the rules must resolve for the competition's variant (<see cref="EditionRulesResolver"/>). In a transaction holding
/// <c>competition.editions:&lt;tenantId&gt;</c> (D22), the label is checked against the competition's editions that
/// aren't cancelled (<c>EDITION_LABEL_TAKEN</c>), <c>MAX_ACTIVE_EDITIONS</c> against the tenant's editions that count,
/// and the first free slug is proposed from the label. Two creates at the limit queue on the lock and the second is refused.
/// </summary>
public sealed class CreateEditionHandler(
    CompetitionsDbContext context,
    EditionRulesResolver rulesResolver,
    EditionCount editions,
    IEntitlements entitlements,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(Guid? EditionId, ProblemHttpResult? Refusal)> HandleAsync(
        Guid competitionId, CreateEditionBody body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("An edition is created under the request's tenant.");

        // Described before anything can refuse, so a refused create is audited.
        audit.Describe(EditionsEndpoints.EntityType);

        var competition = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => new { c.Variant, c.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (competition is null)
        {
            return (null, CompetitionsErrors.CompetitionNotFound.ToProblem());
        }

        if (competition.Status != CompetitionStatus.Active)
        {
            return (null, CompetitionsErrors.CompetitionUnavailable.ToProblem());
        }

        var (details, invalid) = EditionChanges.DetailsOf(body);
        if (details is null)
        {
            return (null, invalid);
        }

        var (rules, unresolved) = await rulesResolver.ResolveAsync(competition.Variant, body.Rules!, cancellationToken);
        if (rules is null)
        {
            return (null, unresolved);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await EditionChanges.LockEditionsAsync(context, tenantId, cancellationToken);

        // Checked again under a share lock on the competition's row: a status change committed since the first read is
        // seen, and one that starts now waits for this transaction, so an archived competition never gains an edition.
        var lockedStatus = await context.Set<Competition>()
            .FromSql($"SELECT * FROM competition.competitions WHERE id = {competitionId} FOR SHARE")
            .AsNoTracking()
            .Select(c => (CompetitionStatus?)c.Status)
            .SingleOrDefaultAsync(cancellationToken);
        if (lockedStatus != CompetitionStatus.Active)
        {
            return (null, (lockedStatus is null ? CompetitionsErrors.CompetitionNotFound : CompetitionsErrors.CompetitionUnavailable).ToProblem());
        }

        // Read after the lock: a new statement, so in READ COMMITTED it sees every edition committed before it.
        if (await EditionChanges.CheckLabelAsync(context, competitionId, details.Label, null, cancellationToken) is { } taken)
        {
            return (null, taken);
        }

        if (await EditionChanges.CheckQuotaAsync(editions, entitlements, cancellationToken) is { } quota)
        {
            return (null, quota.ToProblem());
        }

        var slug = await EditionChanges.SlugAsync(context, competitionId, details.Label, cancellationToken);
        var edition = Edition.Create(competitionId, details, rules, slug, actor, timeProvider.GetUtcNow());
        context.Add(edition);
        audit.Describe(entityId: edition.Id);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: EditionConfiguration.LabelKeyIndex,
        })
        {
            // Not reachable while every write of a label holds the lock; kept so a missed lock can't answer 500.
            return (null, new FieldRefusal(CompetitionsErrors.EditionLabelTaken, "label").ToProblem());
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (edition.Id, null);
    }
}
