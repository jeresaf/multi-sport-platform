using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Tenancy.Contracts.Access;

namespace SportsPlatform.Modules.Competitions.Features;

/// <summary>
/// "Today" for the scope's tenant: the date in its time zone (Q64), from which a roster's day is worked out (S09 D10).
/// The module's own, as Team Operations' and Registry's (no module reads another's implementation).
/// </summary>
public sealed class TenantToday(ITenantAccess access, ITenantContext tenant, TimeProvider timeProvider)
{
    public async Task<DateOnly> GetAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("The tenant's date needs a tenant.");
        var tenantAccess = await access.GetAccessAsync(tenantId, cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} is unknown.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(tenantAccess.TimeZone);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zone).DateTime);
    }
}
