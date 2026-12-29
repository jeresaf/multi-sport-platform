using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// <see cref="ICompetitionStructure"/> (S09 D17, T5b2): an edition with its frozen rules versions read through
/// <see cref="IRulesSnapshots"/>, its approved entrants in registration order (as a draw takes them) and, once published,
/// its current draw's stages, rounds and pairings. Takes no lock.
/// </summary>
internal sealed class CompetitionStructureService(CompetitionsDbContext context, IRulesSnapshots snapshots) : ICompetitionStructure
{
    public async Task<EditionStructureView?> GetAsync(Guid editionId, CancellationToken cancellationToken)
    {
        var edition = await context.Set<Edition>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == editionId, cancellationToken);
        if (edition is null)
        {
            return null;
        }

        var variant = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == edition.CompetitionId)
            .Select(c => c.Variant)
            .SingleAsync(cancellationToken);
        var versions = await context.Set<EditionRulesVersion>().AsNoTracking()
            .Where(v => v.EditionId == editionId)
            .OrderBy(v => v.Version)
            .ToListAsync(cancellationToken);
        var entrants = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.EditionId == editionId && r.Status == RegistrationStatus.Approved)
            .OrderBy(r => EF.Property<DateTimeOffset>(r, AuditColumns.CreatedAt)).ThenBy(r => r.Id)
            .Select(r => new EntrantView(r.Id, r.TeamId))
            .ToListAsync(cancellationToken);

        var rules = versions.Select(v => new EditionRulesView(v.Version, snapshots.Read(v.CanonicalJson), v.EffectiveFrom)).ToList();
        return new EditionStructureView(
            edition.Id,
            edition.CompetitionId,
            variant,
            edition.StartDate,
            edition.EndDate,
            StateOf(edition.Status),
            edition.CurrentRulesVersion is { } current ? rules.Single(v => v.Version == current) : null,
            rules,
            entrants,
            await PublishedAsync(edition, cancellationToken));
    }

    public async Task<IReadOnlyList<EditionOutlineView>> GetOutlinesAsync(IReadOnlyCollection<Guid> editionIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(editionIds);
        if (editionIds.Count == 0)
        {
            return [];
        }

        var editions = await context.Set<Edition>().AsNoTracking()
            .Where(e => editionIds.Contains(e.Id)).Select(e => new { e.Id, e.Status }).ToListAsync(cancellationToken);
        var versions = (await context.Set<EditionRulesVersion>().AsNoTracking()
                .Where(v => editionIds.Contains(v.EditionId)).OrderBy(v => v.Version).ToListAsync(cancellationToken))
            .ToLookup(v => v.EditionId, v => new EditionRulesView(v.Version, snapshots.Read(v.CanonicalJson), v.EffectiveFrom));
        var entrants = (await context.Set<Registration>().AsNoTracking()
                .Where(r => editionIds.Contains(r.EditionId) && r.Status == RegistrationStatus.Approved)
                .OrderBy(r => EF.Property<DateTimeOffset>(r, AuditColumns.CreatedAt)).ThenBy(r => r.Id)
                .Select(r => new { r.EditionId, r.Id, r.TeamId }).ToListAsync(cancellationToken))
            .ToLookup(r => r.EditionId, r => new EntrantView(r.Id, r.TeamId));
        return [.. editions.Select(e => new EditionOutlineView(e.Id, StateOf(e.Status), [.. versions[e.Id]], [.. entrants[e.Id]]))];
    }

    private async Task<PublishedStructureView?> PublishedAsync(Edition edition, CancellationToken cancellationToken)
    {
        if (edition.StructureStatus != StructureStatus.Published || edition.CurrentDrawId is not { } drawId)
        {
            return null;
        }

        var draw = await context.Set<Draw>().AsNoTracking().AsSplitQuery()
            .Include(d => d.Stages).ThenInclude(s => s.Rounds).ThenInclude(r => r.Pairings)
            .SingleAsync(d => d.Id == drawId, cancellationToken);

        // Every registration of the edition: an entrant removed since still stands in its pairings (S10 D3).
        var teams = await context.Set<Registration>().AsNoTracking()
            .Where(r => r.EditionId == edition.Id)
            .ToDictionaryAsync(r => r.Id, r => r.TeamId, cancellationToken);
        return new PublishedStructureView(
            draw.Id,
            draw.OutputHash,
            [.. draw.Stages.OrderBy(s => s.Position).Select(stage => new StageView(
                stage.Id,
                stage.Code,
                stage.Type,
                [.. stage.Rounds.OrderBy(r => r.Number).Select(round => new RoundView(
                    round.Id,
                    round.Number,
                    round.Code,
                    round.BracketPlaces,
                    [.. round.Pairings.OrderBy(p => p.Number).Select(p => new PairingView(
                        p.Id,
                        p.Code,
                        SideOf(p.HomeKind, p.HomeRegistrationId, p.HomeReference),
                        SideOf(p.AwayKind, p.AwayRegistrationId, p.AwayReference),
                        p.IsBye))]))]))]);

        PairingSideView SideOf(PairingSideKind kind, Guid? registrationId, string? pairingCode) =>
            new(kind, registrationId, pairingCode, registrationId is { } id ? teams[id] : null);
    }

    internal static EditionState StateOf(EditionStatus status) => status switch
    {
        EditionStatus.Draft => EditionState.Draft,
        EditionStatus.RegistrationOpen => EditionState.RegistrationOpen,
        EditionStatus.RegistrationClosed => EditionState.RegistrationClosed,
        EditionStatus.InProgress => EditionState.InProgress,
        EditionStatus.Cancelled => EditionState.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
