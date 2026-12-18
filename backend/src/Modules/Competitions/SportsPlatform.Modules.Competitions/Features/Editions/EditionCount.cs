using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// The scope's tenant's editions for <c>MAX_ACTIVE_EDITIONS</c> (S09 D4): every edition that isn't cancelled
/// (<c>DRAFT</c>, <c>REGISTRATION_OPEN</c>, <c>REGISTRATION_CLOSED</c>, <c>IN_PROGRESS</c>), whatever its competition's
/// status, so cancelling frees a place. Read under RLS; a create counts under <c>competition.editions:&lt;tenantId&gt;</c>.
/// </summary>
public sealed class EditionCount(CompetitionsDbContext context) : IQuotaUsage
{
    public const string Code = "MAX_ACTIVE_EDITIONS";

    public Task<int> CountAsync(CancellationToken cancellationToken) =>
        context.Set<Edition>().CountAsync(e => e.Status != EditionStatus.Cancelled, cancellationToken);
}
