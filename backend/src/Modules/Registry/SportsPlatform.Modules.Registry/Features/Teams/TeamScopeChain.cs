using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Registry.Infrastructure;

namespace SportsPlatform.Modules.Registry.Features.Teams;

/// <summary>
/// The <c>TEAM</c> scope (S08 D14) over the scope's tenant (query filter and RLS): nothing is above a team yet (an
/// organisation or a competition doesn't grant its teams' actions), and a role can be assigned at a team of the tenant
/// that isn't <c>ARCHIVED</c>. An archived team's members keep their assignments; Registry's own rules refuse changes to
/// the team. The context is resolved when asked, not when the provider is made: the Host's startup check
/// (<c>ScopeChainRules</c>) makes every provider to read its type, without a database.
/// </summary>
public sealed class TeamScopeChain(IServiceProvider services) : IScopeChainProvider
{
    public AssignmentScope ResourceType => AssignmentScope.Team;

    public Task<IReadOnlyList<ScopeRef>> GetAncestorsAsync(Guid resourceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScopeRef>>([]);

    public Task<bool> ExistsAsync(Guid resourceId, CancellationToken cancellationToken) =>
        services.GetRequiredService<RegistryDbContext>().Set<Team>()
            .AsNoTracking()
            .AnyAsync(t => t.Id == resourceId && t.Status != TeamStatus.Archived, cancellationToken);
}
