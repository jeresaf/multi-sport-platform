using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;

namespace SportsPlatform.Modules.Competitions.Features.Competitions;

/// <summary>
/// The <c>COMPETITION</c> scope (S09 D17) over the scope's tenant (query filter and RLS): nothing is above a competition
/// (a governing organisation doesn't grant its competitions' actions), and a role can be assigned at a competition of
/// the tenant that isn't <c>ARCHIVED</c>; a competition of any status is named with its name. An archived competition's
/// members keep their assignments; Competitions' own rules refuse changes to it. The context is resolved when asked, not
/// when the provider is made: the Host's startup check (<c>ScopeChainRules</c>) makes every provider to read its type,
/// without a database.
/// </summary>
public sealed class CompetitionScopeChain(IServiceProvider services) : IScopeChainProvider
{
    public AssignmentScope ResourceType => AssignmentScope.Competition;

    public Task<IReadOnlyList<ScopeRef>> GetAncestorsAsync(Guid resourceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScopeRef>>([]);

    public Task<bool> ExistsAsync(Guid resourceId, CancellationToken cancellationToken) =>
        services.GetRequiredService<CompetitionsDbContext>().Set<Competition>()
            .AsNoTracking()
            .AnyAsync(c => c.Id == resourceId && c.Status != CompetitionStatus.Archived, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resourceIds);
        return await services.GetRequiredService<CompetitionsDbContext>().Set<Competition>()
            .AsNoTracking()
            .Where(c => resourceIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
    }
}
