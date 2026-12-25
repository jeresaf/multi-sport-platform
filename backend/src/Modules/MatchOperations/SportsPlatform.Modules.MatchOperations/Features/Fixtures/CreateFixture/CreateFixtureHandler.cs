using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;

/// <summary>
/// <c>fixture.create</c> (S10 D7, Q85): an extra draft between two different approved entrants, last in a round of a league
/// stage of the published structure, under <c>operations.fixtures:&lt;tenantId&gt;</c>. It counts in the table like any
/// other; the other stages' contests are the bracket's.
/// </summary>
public sealed class CreateFixtureHandler(
    MatchOperationsDbContext context, FixtureEditions editions, ITenantContext tenantContext, AuditScope audit)
{
    /// <summary>The new contest's ID once committed; otherwise the refusal.</summary>
    public async Task<(Guid ContestId, FieldRefusal? Refusal)> HandleAsync(
        Guid competitionId, Guid editionId, CreateFixtureRequest request, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A fixture is added under the request's tenant.");
        if (request is not { RoundId: { } roundId, HomeRegistrationId: { } homeId, AwayRegistrationId: { } awayId })
        {
            throw new InvalidOperationException("Validate the request first.");
        }

        // Described before anything can refuse, so a refusal is audited; on the edition until there is a contest.
        var metadata = new { editionId, roundId, homeRegistrationId = homeId, awayRegistrationId = awayId };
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

        var place = structure.Stages
            .SelectMany((stage, index) => stage.Rounds.Select(round => (Stage: stage, Position: index + 1, Round: round)))
            .SingleOrDefault(p => p.Round.RoundId == roundId);
        if (place.Round is null)
        {
            return Refuse(new(MatchOperationsErrors.FixtureRoundNotFound, "roundId"));
        }

        if (place.Stage.Type != StageType.League)
        {
            return Refuse(new(MatchOperationsErrors.FixtureStageInvalid, "roundId"));
        }

        var entrants = edition.Entrants.ToDictionary(e => e.RegistrationId);
        if (!entrants.TryGetValue(homeId, out var home))
        {
            return Refuse(new(MatchOperationsErrors.FixtureEntrantInvalid, "homeRegistrationId"));
        }

        if (homeId == awayId || !entrants.TryGetValue(awayId, out var away))
        {
            return Refuse(new(MatchOperationsErrors.FixtureEntrantInvalid, "awayRegistrationId"));
        }

        // After the round's pairings, byes and ungenerated ones too, and its earlier extra fixtures.
        var last = await context.Set<Contest>()
            .Where(c => c.EditionId == editionId && c.RoundId == roundId)
            .MaxAsync(c => (int?)c.Sequence, cancellationToken);
        var contest = Contest.AddByHand(
            competitionId,
            editionId,
            edition.Variant,
            structure.DrawId,
            new PlannedContest(
                place.Stage.StageId, place.Position, place.Stage.Code, roundId, place.Round.Number, place.Round.Code,
                PairingId: null, PairingCode: null, Math.Max(place.Round.Pairings.Count, last ?? 0) + 1, SideOf(home), SideOf(away)));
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

    private static PlannedSide SideOf(EntrantView entrant) => new(ParticipantKind.Entrant, entrant.RegistrationId, entrant.TeamId, null);

    private static (Guid, FieldRefusal?) Refuse(FieldRefusal refusal) => (Guid.Empty, refusal);
}
