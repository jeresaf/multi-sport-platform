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
    public async Task<Result<EditionStructureView>> FindForChangeAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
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
