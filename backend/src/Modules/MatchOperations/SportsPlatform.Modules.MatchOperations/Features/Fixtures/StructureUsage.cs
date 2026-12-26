using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>Tells Competitions whether published contests stand on a structure it would reopen (S10 D15).</summary>
public sealed class StructureUsage(MatchOperationsDbContext context) : IStructureUsage
{
    public string LockKeyOf(Guid tenantId) => FixtureChanges.LockKeyOf(tenantId);

    public Task<bool> IsInUseAsync(Guid editionId, CancellationToken cancellationToken) =>
        context.Set<Contest>().AnyAsync(
            c => c.EditionId == editionId && c.Publication == FixturePublication.Published && c.Status != ContestStatus.Cancelled,
            cancellationToken);
}
