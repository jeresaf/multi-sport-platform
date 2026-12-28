using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary>
/// The <c>CONTEST</c> scope (S11 D1) over the scope's tenant (query filter and RLS). Above a contest is its competition, and
/// not its teams: a team manager would otherwise hold their team's actions at the contest, on the opponent too. A role can be
/// assigned at a published contest that isn't over or off, in a competition that isn't archived. A draft is no contest yet:
/// it has nothing above it and no name. Services are resolved when asked, not when the provider is made: the Host's startup
/// check (<c>ScopeChainRules</c>) makes every provider without a database.
/// </summary>
public sealed class ContestScopeChain(IServiceProvider services) : IScopeChainProvider
{
    public AssignmentScope ResourceType => AssignmentScope.Contest;

    public async Task<IReadOnlyList<ScopeRef>> GetAncestorsAsync(Guid resourceId, CancellationToken cancellationToken) =>
        await Published().Where(c => c.Id == resourceId).Select(c => (Guid?)c.CompetitionId).SingleOrDefaultAsync(cancellationToken) is { } competition
            ? [new ScopeRef(AssignmentScope.Competition, competition)]
            : [];

    public async Task<bool> ExistsAsync(Guid resourceId, CancellationToken cancellationToken)
    {
        var edition = await Published()
            .Where(c => c.Id == resourceId && c.Status != ContestStatus.Cancelled && c.Status != ContestStatus.Abandoned
                && c.Status != ContestStatus.Ended && c.Status != ContestStatus.Closed)
            .Select(c => (Guid?)c.EditionId)
            .SingleOrDefaultAsync(cancellationToken);
        return edition is { } id
            && (await services.GetRequiredService<ICompetitionDirectory>().GetEditionsAsync([id], cancellationToken))
                .Any(e => !e.Competition.IsArchived);
    }

    /// <summary>The two sides, named as on the contest's day, and that day: "Kisaasi Kestrels FC v Nakawa Nomads FC, 6 February 2027".</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resourceIds);
        if (resourceIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var reader = services.GetRequiredService<PublishedFixtureReader>();
        return (await reader.ReadAllAsync(reader.Published().Where(f => resourceIds.Contains(f.Contest.Id)), cancellationToken))
            .ToDictionary(f => f.Contest.Id, NameOf);
    }

    private IQueryable<Contest> Published() => services.GetRequiredService<MatchOperationsDbContext>().Set<Contest>()
        .AsNoTracking()
        .Where(c => c.Publication == FixturePublication.Published);

    private static string NameOf(PublishedFixtureView fixture) => string.Create(
        CultureInfo.InvariantCulture, $"{NameOf(fixture.Home)} v {NameOf(fixture.Away)}, {fixture.Version.LocalDate:d MMMM yyyy}");

    private static string NameOf(PublishedSide side) => side.Team?.Name ?? SlotWords.Of(side.Kind, side.SourcePairingCode);
}
