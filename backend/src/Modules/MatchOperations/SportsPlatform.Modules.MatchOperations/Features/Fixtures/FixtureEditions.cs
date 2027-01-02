using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>The edition whose fixtures a command changes, with what every such command refuses (S10 D4).</summary>
public sealed class FixtureEditions(ICompetitionDirectory competitions, ICompetitionStructure structures)
{
    /// <summary>
    /// The edition, read after the command's lock: <c>FIXTURE_EDITION_NOT_FOUND</c> when the competition has no such
    /// edition, <c>FIXTURE_COMPETITION_ARCHIVED</c>, or <c>FIXTURE_EDITION_STATUS_INVALID</c> for a cancelled one.
    /// </summary>
    public Task<Result<EditionStructureView>> FindForChangeAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken) =>
        FindAsync(competitionId, editionId, evenArchived: false, cancellationToken);

    /// <summary>As <see cref="FindForChangeAsync"/>, in an archived competition too: a contest that has started may finish (S11 D13).</summary>
    public Task<Result<EditionStructureView>> FindToFinishAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken) =>
        FindAsync(competitionId, editionId, evenArchived: true, cancellationToken);

    private async Task<Result<EditionStructureView>> FindAsync(
        Guid competitionId, Guid editionId, bool evenArchived, CancellationToken cancellationToken)
    {
        var found = (await competitions.GetEditionsAsync([editionId], cancellationToken)).SingleOrDefault();
        if (found is null || found.Competition.Id != competitionId)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        if (found.Competition.IsArchived && !evenArchived)
        {
            return MatchOperationsErrors.FixtureCompetitionArchived;
        }

        var edition = await structures.GetAsync(editionId, cancellationToken)
            ?? throw new InvalidOperationException("An edition is never deleted, so the one just read exists.");
        return edition.Status == EditionState.Cancelled
            ? MatchOperationsErrors.FixtureEditionStatusInvalid
            : Result.Success(edition);
    }

    /// <summary>How long a contest takes (D9): every period of the edition's current rules, breaks included.</summary>
    public static TimeSpan DurationOf(EditionStructureView edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var rules = edition.CurrentRules ?? throw new InvalidOperationException("Publishing a structure freezes the rules.");
        return TimeSpan.FromSeconds(rules.Snapshot.Values.Contest.PeriodSeconds.Values.Sum());
    }
}
