using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublishFixtures;

/// <summary>How many fixtures were published, and the drafts left out because they name a removed entrant, in playing order.</summary>
public sealed record PublishFixturesResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Published,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<Guid> WithRemovedEntrant);

/// <summary>
/// <c>fixture.publish</c> (S10 D12), under <c>operations.fixtures:&lt;tenantId&gt;</c>: the drafts asked for, all or nothing
/// apart from those naming a removed entrant. Their conflicts are found again under the lock, among themselves and with the
/// tenant's published fixtures, so two publishes at once can't both book a team.
/// </summary>
public sealed class PublishFixturesHandler(
    MatchOperationsDbContext context,
    FixtureEditions editions,
    FixtureConflictFinder finder,
    FixtureReader reader,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    public async Task<(PublishFixturesResponse? Response, ProblemHttpResult? Refusal)> HandleAsync(
        Guid competitionId, Guid editionId, PublishFixturesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("Fixtures are published under the request's tenant.");

        // Described before anything can refuse, so a refusal is audited.
        Describe();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await FixtureChanges.LockAsync(context, tenantId, cancellationToken);
        var found = await editions.FindForChangeAsync(competitionId, editionId, cancellationToken);
        if (found.IsFailure)
        {
            return Refuse(new(found.Error));
        }

        var edition = found.Value;
        if (edition.Status is not (EditionState.RegistrationOpen or EditionState.RegistrationClosed or EditionState.InProgress))
        {
            return Refuse(new(MatchOperationsErrors.FixtureEditionStatusInvalid));
        }

        var (chosen, refusal) = await ChooseAsync(edition, request, cancellationToken);
        if (refusal is not null)
        {
            return Refuse(refusal);
        }

        var entrants = FixtureReader.EntrantsOf(edition);
        var withRemoved = chosen.Where(c => c.Participants.Any(p => p.RegistrationId is { } id && !entrants.Contains(id))).ToList();
        var drafts = chosen.Except(withRemoved).ToList();
        var response = new PublishFixturesResponse(drafts.Count, [.. withRemoved.Select(c => c.Id)]);
        if (drafts.Count == 0)
        {
            Describe(published: 0, withRemoved.Count);
            return (response, null);
        }

        var undated = drafts.Where(c => c.StartsAt is null).Select(c => c.Id).ToList();
        if (undated.Count > 0)
        {
            var problem = new FieldRefusal(MatchOperationsErrors.FixtureNotScheduled).ToProblem();
            problem.ProblemDetails.Extensions[PublishFixturesUnprocessableProblem.FixturesExtension] = undated;
            return (null, problem);
        }

        var conflicts = await finder.FindToPublishAsync(edition, [.. drafts.Select(c => c.Id)], cancellationToken);
        var refused = conflicts.Values.SelectMany(c => c).Any(c => c.Severity == ConflictHandling.Refuse);
        if (refused || (conflicts.Count > 0 && request.ConflictsReviewed != true))
        {
            var problem = new FieldRefusal(
                refused ? MatchOperationsErrors.FixtureConflict : MatchOperationsErrors.FixtureConflictReviewRequired).ToProblem();
            var described = await reader.DescribeAsync(conflicts, cancellationToken);
            problem.ProblemDetails.Extensions[FixtureConflictProblem.ConflictsExtension] = drafts
                .Where(c => described.ContainsKey(c.Id))
                .Select(c => new ConflictedFixtureResponse(c.Id, described[c.Id]))
                .ToList();
            return (null, problem);
        }

        var now = timeProvider.GetUtcNow();
        foreach (var contest in drafts)
        {
            contest.Publish(actor, now);
        }

        context.Publish(
            new FixturesPublished.V1(tenantId, competitionId, editionId, [.. drafts.Select(c => c.Id)], now),
            FixturesEndpoints.EditionEntityType,
            editionId);
        Describe(drafts.Count, withRemoved.Count, conflicts.Count);
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return Refuse(new(saved.Error));
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return (response, null);

        // What was asked for, then what came of it.
        void Describe(int? published = null, int? withRemovedEntrant = null, int? withConflicts = null) => audit.Describe(
            FixturesEndpoints.EditionEntityType,
            editionId,
            metadata: new
            {
                request.StageId,
                Rounds = request.RoundIds?.Count,
                Fixtures = request.ContestIds?.Count,
                request.ConflictsReviewed,
                Published = published,
                WithRemovedEntrant = withRemovedEntrant,
                WithConflicts = withConflicts,
            });
    }

    /// <summary>The drafts asked for, in playing order, all of the published draw; or why they can't be published.</summary>
    private async Task<(IReadOnlyList<Contest> Chosen, FieldRefusal? Refusal)> ChooseAsync(
        EditionStructureView edition, PublishFixturesRequest request, CancellationToken cancellationToken)
    {
        var contests = context.Set<Contest>().Include(c => c.Participants).Where(c => c.EditionId == edition.EditionId);
        if (request.ContestIds is { } contestIds)
        {
            contests = contests.Where(c => contestIds.Contains(c.Id));
        }
        else
        {
            contests = contests.Where(c => c.Publication == FixturePublication.Draft);
            if (request.StageId is { } stageId)
            {
                contests = contests.Where(c => c.StageId == stageId);
            }

            if (request.RoundIds is { } roundIds)
            {
                contests = contests.Where(c => roundIds.Contains(c.RoundId));
            }
        }

        var chosen = await contests
            .OrderBy(c => c.StagePosition).ThenBy(c => c.RoundNumber).ThenBy(c => c.Sequence).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        if (request.ContestIds is { } named)
        {
            if (named.Distinct().Count() != chosen.Count)
            {
                return ([], new(MatchOperationsErrors.ContestNotFound, "contestIds"));
            }

            if (chosen.Any(c => c.Publication != FixturePublication.Draft))
            {
                return ([], new(MatchOperationsErrors.FixturePublicationInvalid, "contestIds"));
            }
        }

        // Before the rounds are looked up: those of a draft of an earlier draw are gone from the structure.
        if (edition.Structure is not { } structure || chosen.Any(c => c.DrawId != structure.DrawId))
        {
            return ([], new(MatchOperationsErrors.FixtureStructureChanged));
        }

        return MissingPlace(structure, request) is { } field
            ? ([], new(MatchOperationsErrors.FixtureRoundNotFound, field))
            : (chosen, null);
    }

    /// <summary>The field that names a stage, or a round (of that stage when one is named), the structure doesn't have, or null.</summary>
    private static string? MissingPlace(PublishedStructureView structure, PublishFixturesRequest request)
    {
        var stages = structure.Stages.Where(stage => request.StageId is not { } id || stage.StageId == id).ToList();
        var rounds = stages.SelectMany(stage => stage.Rounds).Select(round => round.RoundId).ToHashSet();
        return stages.Count == 0 ? "stageId"
            : request.RoundIds?.All(rounds.Contains) == false ? "roundIds"
            : null;
    }

    private static (PublishFixturesResponse?, ProblemHttpResult?) Refuse(FieldRefusal refusal) => (null, refusal.ToProblem());
}
