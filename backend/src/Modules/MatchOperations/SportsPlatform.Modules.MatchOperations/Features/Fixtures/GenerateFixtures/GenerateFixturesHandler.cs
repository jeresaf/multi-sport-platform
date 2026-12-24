using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.GenerateFixtures;

/// <summary>What <c>fixture.generate</c> did: the drafts created, and the earlier draw's drafts deleted, the manual ones apart.</summary>
public sealed record GenerateFixturesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid DrawId,
    [property: PersonalData(PersonalDataClass.Internal)] int Created,
    [property: PersonalData(PersonalDataClass.Internal)] int RemovedGenerated,
    [property: PersonalData(PersonalDataClass.Internal)] int RemovedManual);

/// <summary>
/// <c>fixture.generate</c> (S10 D4, D5): under <c>operations.fixtures:&lt;tenantId&gt;</c>, a draft for each pairing of the
/// published structure that isn't a bye and has no contest yet, whatever that contest's status. Drafts of an earlier draw are
/// deleted first. A structure reopened while this runs leaves drafts of a replaced draw, which the next run deletes.
/// </summary>
public sealed class GenerateFixturesHandler(
    MatchOperationsDbContext context,
    ICompetitionDirectory competitions,
    ICompetitionStructure structures,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<Result<GenerateFixturesResponse>> HandleAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Fixtures are generated under the request's tenant.");

        // Described before anything can refuse, so a refusal is audited.
        audit.Describe(FixturesEndpoints.EditionEntityType, editionId);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var found = (await competitions.GetEditionsAsync([editionId], cancellationToken)).SingleOrDefault();
        if (found is null || found.Competition.Id != competitionId)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        if (found.Competition.IsArchived)
        {
            return MatchOperationsErrors.FixtureCompetitionArchived;
        }

        var edition = await structures.GetAsync(editionId, cancellationToken)
            ?? throw new InvalidOperationException("An edition is never deleted, so the one just read exists.");
        if (edition.Status == EditionState.Cancelled)
        {
            return MatchOperationsErrors.FixtureEditionStatusInvalid;
        }

        if (edition.Structure is not { } structure)
        {
            return MatchOperationsErrors.FixtureStructureNotPublished;
        }

        var plan = FixturePlan.Of(structure);
        var replaced = await context.Set<Contest>().Include(c => c.Participants)
            .Where(c => c.EditionId == editionId && c.Publication == FixturePublication.Draft && c.DrawId != structure.DrawId)
            .ToListAsync(cancellationToken);
        var taken = (await context.Set<Contest>()
                .Where(c => c.EditionId == editionId && c.DrawId == structure.DrawId && c.PairingId != null)
                .Select(c => c.PairingId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var created = plan.Contests
            .Where(planned => !taken.Contains(planned.PairingId))
            .Select(planned => Contest.Generate(competitionId, editionId, edition.Variant, structure.DrawId, planned))
            .ToList();
        var manual = replaced.Count(c => c.Source == ContestSource.Manual);
        var response = new GenerateFixturesResponse(structure.DrawId, created.Count, replaced.Count - manual, manual);
        audit.Describe(metadata: new
        {
            drawId = response.DrawId,
            created = response.Created,
            removedGenerated = response.RemovedGenerated,
            removedManual = response.RemovedManual,
            outputHash = plan.OutputHash,
        });

        context.RemoveRange(replaced);
        context.AddRange(created);
        if (created.Count + replaced.Count > 0)
        {
            var rules = edition.CurrentRules ?? throw new InvalidOperationException("Publishing a structure freezes the rules.");
            context.Add(new FixtureGenerationRun(
                editionId,
                structure.DrawId,
                structure.OutputHash,
                rules.Version,
                created.Count,
                replaced.Count,
                plan.OutputHash,
                actor,
                timeProvider.GetUtcNow()));
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return Result.Success(response);
    }
}
