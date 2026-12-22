using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;

/// <summary>
/// <c>edition.rosters.lock</c> (S09 D9, T4c): under the rosters lock, every <c>APPROVED</c> roster of the edition whose team
/// is still an entrant goes to <c>LOCKED</c>, each evaluated and publishing <c>RosterLocked.V1</c> as a single lock does;
/// the others are left as they are. An archived competition is <c>COMPETITION_ARCHIVED</c> and a cancelled edition
/// <c>EDITION_STATUS_INVALID</c>; nothing to lock changes nothing. Takes no version (the edition doesn't change).
/// </summary>
public sealed class LockAllRostersHandler(
    CompetitionsDbContext context,
    RosterEligibility eligibility,
    TenantToday tenantToday,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<ProblemHttpResult?> LockAllAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Rosters change under the request's tenant.");

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(EditionsEndpoints.EntityType, editionId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await RosterChanges.LockRostersAsync(context, tenantId, cancellationToken);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (variant is null)
        {
            return competitionRefusal;
        }

        var (edition, editionRefusal) = await RegistrationChanges.LockEditionAsync(context, competitionId, editionId, cancellationToken);
        if (edition is null)
        {
            return editionRefusal;
        }

        if (edition.Status == EditionStatus.Cancelled)
        {
            return CompetitionsErrors.EditionStatusInvalid.ToProblem();
        }

        // A withdrawal or a disqualification waits on the registrations' rows, as a single lock's does.
        var entrants = await context.Set<Registration>()
            .FromSql($"SELECT *, xmin FROM competition.registrations WHERE edition_id = {editionId} AND status = 'APPROVED' FOR SHARE")
            .AsNoTracking()
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        var rosters = await context.Set<Roster>()
            .Include(r => r.Entries)
            .Where(r => r.EditionId == editionId && r.Status == RosterStatus.Approved && entrants.Contains(r.RegistrationId))
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var today = await tenantToday.GetAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var roster in rosters)
        {
            var locked = roster.Lock(edition, actor, now);
            if (locked.IsFailure)
            {
                throw new InvalidOperationException("An approved roster can always be locked.");
            }

            await eligibility.EvaluateAsync(edition, roster, roster.Entries, today, cancellationToken);
        }

        audit.Describe(metadata: new { lockedRosterIds = rosters.Select(r => r.Id).ToList() });
        if (rosters.Count > 0)
        {
            var saved = await RosterChanges.SaveAsync(context, cancellationToken);
            if (saved.IsFailure)
            {
                return saved.Error.ToProblem();
            }
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }
}

/// <summary><c>POST …/competitions/{competitionId}/editions/{editionId}/rosters/lock</c>.</summary>
internal static class LockAllRostersEndpoint
{
    public static void Map(IEndpointRouteBuilder rosters)
    {
        rosters.MapPost("/lock", async Task<Results<Ok<RosterListResponse>, ProblemHttpResult>> (
                    Guid competitionId, Guid editionId, LockAllRostersHandler handler, RosterReader reader,
                    CancellationToken cancellationToken) =>
                await handler.LockAllAsync(competitionId, editionId, cancellationToken) is { } refusal
                    ? refusal
                    : TypedResults.Ok((await reader.ListAsync(competitionId, editionId, cancellationToken))!))
            .WithName("LockAllRosters")
            .WithSummary("Lock every approved roster of an edition")
            .WithDescription(
                "APPROVED → LOCKED for every roster of the edition whose team is still an entrant, as POST …/rosters/{rosterId}/lock " +
                "does for one: each roster's active entries are evaluated again and recorded, and each publishes RosterLocked.V1. " +
                "Rosters in any other status are left as they are; with none approved, nothing changes. The competition must not " +
                "be archived (COMPETITION_ARCHIVED) and the edition not cancelled (409 EDITION_STATUS_INVALID); an edition of " +
                "another competition is EDITION_NOT_FOUND. No body. Answers the edition's rosters as GET …/rosters does.")
            .RequireAction(CompetitionsActions.EditionRostersLock)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ProducesErrors(
                CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived, CompetitionsErrors.EditionNotFound,
                CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.RosterConcurrencyConflict);
    }
}
