using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// Reads an edition's structure and draws as the admin sees them (S09 D13, D18). Staleness is worked out on each read from
/// the approved entrants and the current rules (owner, S09-T5a plan). Takes no lock.
/// </summary>
public sealed class StructureReader(CompetitionsDbContext context, IRulesSnapshots snapshots, ITeamDirectory teams)
{
    /// <summary>The edition's structure, or null when the edition isn't <paramref name="competitionId"/>'s.</summary>
    public async Task<StructureResponse?> GetAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await FindEditionAsync(competitionId, editionId, cancellationToken);
        if (edition is null)
        {
            return null;
        }

        if (edition.CurrentDrawId is not { } drawId)
        {
            return new StructureResponse(editionId, edition.StructureStatus, false, [], null, []);
        }

        var draw = await context.Set<Draw>().AsNoTracking().AsSplitQuery()
            .Include(d => d.Stages).ThenInclude(s => s.Rounds).ThenInclude(r => r.Pairings)
            .SingleAsync(d => d.Id == drawId, cancellationToken);
        var stale = await StalenessAsync(edition, draw, cancellationToken);
        var entrants = await NameAsync(edition, draw.Entrants.OfType<Guid>(), cancellationToken);
        return new StructureResponse(
            editionId,
            edition.StructureStatus,
            stale.Count > 0,
            stale,
            ToResponse(draw, current: true),
            [.. draw.Stages.OrderBy(s => s.Position).Select(stage => new StageResponse(
                stage.Code,
                stage.Type,
                [.. stage.Rounds.OrderBy(r => r.Number).Select(round => new RoundResponse(
                    round.Number,
                    round.Code,
                    round.BracketPlaces,
                    [.. round.Pairings.OrderBy(p => p.Number).Select(p => new PairingResponse(
                        p.Code,
                        SideOf(p.HomeKind, p.HomeRegistrationId, p.HomeReference, entrants),
                        SideOf(p.AwayKind, p.AwayRegistrationId, p.AwayReference, entrants),
                        p.IsBye))]))]))]);
    }

    /// <summary>The edition's draws, newest first, or null when the edition isn't <paramref name="competitionId"/>'s.</summary>
    public async Task<DrawListResponse?> ListAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await FindEditionAsync(competitionId, editionId, cancellationToken);
        if (edition is null)
        {
            return null;
        }

        var draws = await context.Set<Draw>().AsNoTracking()
            .Where(d => d.EditionId == editionId)
            .OrderByDescending(d => d.Sequence)
            .ToListAsync(cancellationToken);
        return new DrawListResponse([.. draws.Select(d => ToResponse(d, d.Id == edition.CurrentDrawId))]);
    }

    /// <summary>The structure's status and whether its draw is stale, for the edition read's checklist.</summary>
    public async Task<(StructureStatus Status, bool Stale)> SummaryAsync(Edition edition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        if (edition.CurrentDrawId is not { } drawId || edition.StructureStatus != StructureStatus.Draft)
        {
            return (edition.StructureStatus, false);
        }

        var draw = await context.Set<Draw>().AsNoTracking().SingleAsync(d => d.Id == drawId, cancellationToken);
        return (edition.StructureStatus, (await StalenessAsync(edition, draw, cancellationToken)).Count > 0);
    }

    /// <summary>Why the draft structure's draw no longer matches the edition (D13); none once published.</summary>
    public async Task<IReadOnlyList<StaleReason>> StalenessAsync(Edition edition, Draw draw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(draw);
        if (edition.StructureStatus != StructureStatus.Draft)
        {
            return [];
        }

        var entrants = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.EditionId == edition.Id && r.Status == RegistrationStatus.Approved)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        return DrawStaleness.Of(edition.StructureStatus, draw, entrants, snapshots.Read(edition.RulesCanonicalJson));
    }

    private Task<Edition?> FindEditionAsync(Guid competitionId, Guid editionId, CancellationToken cancellationToken) =>
        context.Set<Edition>().AsNoTracking()
            .SingleOrDefaultAsync(e => e.Id == editionId && e.CompetitionId == competitionId, cancellationToken);

    private async Task<Dictionary<Guid, DrawEntrantResponse>> NameAsync(
        Edition edition, IEnumerable<Guid> registrationIds, CancellationToken cancellationToken)
    {
        var ids = registrationIds.Distinct().ToList();
        var registrations = await context.Set<Registration>().AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Select(r => new { r.Id, r.TeamId, r.Status })
            .ToListAsync(cancellationToken);
        var named = (await teams.GetSummariesAsync([.. registrations.Select(r => r.TeamId).Distinct()], edition.StartDate, cancellationToken))
            .ToDictionary(team => team.Id);

        // A drawn registration and its team are never deleted (history over overwrite), so each is named.
        return registrations.ToDictionary(
            r => r.Id,
            r => named.TryGetValue(r.TeamId, out var team)
                ? new DrawEntrantResponse(r.Id, r.Status, new RegistrationTeamResponse(team.Id, team.Name, team.ShortName, team.Code, team.Status))
                : throw new InvalidOperationException("A drawn team exists in its tenant."));
    }

    private static PairingSideResponse SideOf(
        PairingSideKind kind, Guid? registrationId, string? reference, Dictionary<Guid, DrawEntrantResponse> entrants) =>
        new(kind, registrationId is { } id ? entrants[id] : null, reference);

    private static DrawResponse ToResponse(Draw d, bool current) => new(
        d.Id,
        d.Kind,
        d.Seeding,
        d.Seed.ToString(CultureInfo.InvariantCulture),
        d.Entrants,
        d.Parameters,
        d.FormatCode,
        d.FormatVersion,
        d.OutputHash,
        d.Reason,
        d.DrawnBy,
        d.DrawnAt,
        current);
}
