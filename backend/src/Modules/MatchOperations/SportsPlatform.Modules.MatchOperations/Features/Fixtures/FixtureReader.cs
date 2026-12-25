using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>What the fixtures' admin reads share (S10 D19): the edition, and contests answered with their teams and flags. Takes no lock.</summary>
public sealed class FixtureReader(ICompetitionStructure structures, ITeamDirectory teams)
{
    /// <summary>The edition, or null when the tenant's competition <paramref name="competitionId"/> has no such edition.</summary>
    public async Task<EditionStructureView?> FindEditionAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await structures.GetAsync(editionId, cancellationToken);
        return edition?.CompetitionId == competitionId ? edition : null;
    }

    /// <summary>The contests of <paramref name="contests"/>, in its order.</summary>
    public async Task<IReadOnlyList<FixtureResponse>> ReadAsync(
        EditionStructureView edition, IQueryable<Contest> contests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var rows = await contests.AsNoTracking()
            .Select(c => new { Contest = c, c.Participants, Version = EF.Property<uint>(c, AuditColumns.Version) })
            .ToListAsync(cancellationToken);
        var names = await TeamsAsync(rows.SelectMany(row => row.Participants).Select(p => p.TeamId), cancellationToken);
        var entrants = EntrantsOf(edition);
        return
        [
            .. rows.Select(row =>
            {
                var contest = row.Contest;
                var home = SideOf(row.Participants.Single(p => p.Side == ContestSide.Home));
                var away = SideOf(row.Participants.Single(p => p.Side == ContestSide.Away));
                return new FixtureResponse(
                    contest.Id,
                    contest.Source,
                    new FixtureStageResponse(contest.StageId, contest.StagePosition, contest.StageCode),
                    new FixtureRoundResponse(contest.RoundId, contest.RoundNumber, contest.RoundCode),
                    contest.PairingCode,
                    contest.Sequence,
                    contest.Publication,
                    contest.Status,
                    home,
                    away,
                    contest.DrawId != edition.Structure?.DrawId,
                    home.Removed || away.Removed,
                    row.Version);
            }),
        ];

        FixtureSideResponse SideOf(ContestParticipant side) => new(
            side.Kind,
            side.RegistrationId,
            side.TeamId is { } team ? names.GetValueOrDefault(team) : null,
            side.RegistrationId is { } registration && !entrants.Contains(registration),
            side.SourcePairingCode);
    }

    /// <summary>The teams by ID, with their current names.</summary>
    public async Task<IReadOnlyDictionary<Guid, FixtureTeamResponse>> TeamsAsync(IEnumerable<Guid?> teamIds, CancellationToken cancellationToken)
    {
        var ids = teamIds.OfType<Guid>().Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<Guid, FixtureTeamResponse>()
            : (await teams.GetSummariesAsync(ids, onDate: null, cancellationToken))
                .ToDictionary(team => team.Id, team => new FixtureTeamResponse(team.Id, team.Name, team.ShortName, team.Code));
    }

    /// <summary>The registrations that are entrants now.</summary>
    public static IReadOnlySet<Guid> EntrantsOf(EditionStructureView edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return edition.Entrants.Select(entrant => entrant.RegistrationId).ToHashSet();
    }
}
