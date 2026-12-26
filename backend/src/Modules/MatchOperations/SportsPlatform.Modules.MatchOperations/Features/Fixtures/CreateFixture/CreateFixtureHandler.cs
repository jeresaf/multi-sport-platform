using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;

/// <summary>
/// <c>fixture.create</c> (S10 D7, Q85), under <c>operations.fixtures:&lt;tenantId&gt;</c>, in the published structure: a draft
/// to replace a pairing's cancelled contests, with its sides and place; or an extra one between two different approved
/// entrants, last in a round of a league stage. That counts in the table like any other; the other stages' contests are
/// the bracket's.
/// </summary>
public sealed class CreateFixtureHandler(
    MatchOperationsDbContext context, FixtureEditions editions, ITenantContext tenantContext, AuditScope audit)
{
    /// <summary>The new contest's ID once committed; otherwise the refusal.</summary>
    public async Task<(Guid ContestId, FieldRefusal? Refusal)> HandleAsync(
        Guid competitionId, Guid editionId, CreateFixtureRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is added under the request's tenant.");
        // Described before anything can refuse, so a refusal is audited; on the edition until there is a contest.
        var metadata = new { editionId, request.PairingId, request.RoundId, request.HomeRegistrationId, request.AwayRegistrationId };
        audit.Describe(FixturesEndpoints.EditionEntityType, editionId, metadata: metadata);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var found = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (found.IsFailure)
        {
            return Refuse(new(found.Error));
        }

        var edition = found.Value;
        if (edition.Structure is not { } structure)
        {
            return Refuse(new(MatchOperationsErrors.FixtureStructureNotPublished));
        }

        var (contest, refusal) = request.PairingId is { } pairingId
            ? await ReplaceAsync(edition, structure, pairingId, cancellationToken)
            : await AddAsync(edition, structure, request, cancellationToken);
        if (refusal is not null || contest is null)
        {
            return (Guid.Empty, refusal);
        }

        context.Add(contest);
        audit.Describe(FixturesEndpoints.ContestEntityType, contest.Id, metadata: metadata);

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Refuse(new(saved.Error));
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (contest.Id, null);
    }

    /// <summary>A replacement for a pairing whose contests were all cancelled, or why there can't be one.</summary>
    private async Task<(Contest? Contest, FieldRefusal? Refusal)> ReplaceAsync(
        EditionStructureView edition, PublishedStructureView structure, Guid pairingId, CancellationToken cancellationToken)
    {
        if (FixturePlan.Of(structure).Contests.SingleOrDefault(planned => planned.PairingId == pairingId) is not { } planned)
        {
            return (null, new(MatchOperationsErrors.FixtureRoundNotFound, "pairingId"));
        }

        // None yet: generating makes the first.
        var statuses = await context.Set<Contest>()
            .Where(c => c.EditionId == edition.EditionId && c.PairingId == pairingId)
            .Select(c => c.Status)
            .ToListAsync(cancellationToken);
        return statuses.Count == 0 || statuses.Any(status => status != ContestStatus.Cancelled)
            ? (null, new(MatchOperationsErrors.FixturePairingInUse, "pairingId"))
            : (Contest.Replace(edition.CompetitionId, edition.EditionId, edition.Variant, structure.DrawId, planned), null);
    }

    /// <summary>An extra contest, or why there can't be one.</summary>
    private async Task<(Contest? Contest, FieldRefusal? Refusal)> AddAsync(
        EditionStructureView edition, PublishedStructureView structure, CreateFixtureRequest request, CancellationToken cancellationToken)
    {
        if (request is not { RoundId: { } roundId, HomeRegistrationId: { } homeId, AwayRegistrationId: { } awayId })
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        var place = structure.Stages
            .SelectMany((stage, index) => stage.Rounds.Select(round => (Stage: stage, Position: index + 1, Round: round)))
            .SingleOrDefault(p => p.Round.RoundId == roundId);
        if (place.Round is null)
        {
            return (null, new(MatchOperationsErrors.FixtureRoundNotFound, "roundId"));
        }

        if (place.Stage.Type != StageType.League)
        {
            return (null, new(MatchOperationsErrors.FixtureStageInvalid, "roundId"));
        }

        var entrants = edition.Entrants.ToDictionary(e => e.RegistrationId);
        if (!entrants.TryGetValue(homeId, out var home))
        {
            return (null, new(MatchOperationsErrors.FixtureEntrantInvalid, "homeRegistrationId"));
        }

        if (homeId == awayId || !entrants.TryGetValue(awayId, out var away))
        {
            return (null, new(MatchOperationsErrors.FixtureEntrantInvalid, "awayRegistrationId"));
        }

        // After the round's pairings, byes and ungenerated ones too, and its earlier extra fixtures.
        var last = await context.Set<Contest>()
            .Where(c => c.EditionId == edition.EditionId && c.RoundId == roundId)
            .MaxAsync(c => (int?)c.Sequence, cancellationToken);
        var contest = Contest.AddByHand(
            edition.CompetitionId,
            edition.EditionId,
            edition.Variant,
            structure.DrawId,
            new PlannedContest(
                place.Stage.StageId, place.Position, place.Stage.Code, roundId, place.Round.Number, place.Round.Code,
                PairingId: null, PairingCode: null, Math.Max(place.Round.Pairings.Count, last ?? 0) + 1, SideOf(home), SideOf(away)));
        return (contest, null);
    }

    private static PlannedSide SideOf(EntrantView entrant) => new(ParticipantKind.Entrant, entrant.RegistrationId, entrant.TeamId, null);

    private static (Guid, FieldRefusal?) Refuse(FieldRefusal refusal) => (Guid.Empty, refusal);
}
