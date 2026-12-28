using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Tenancy.Contracts.Settings;
using SportsPlatform.Modules.Tenancy.Domain.Settings;
using SportsPlatform.Modules.Tenancy.Infrastructure;
using DomainConsent = SportsPlatform.Modules.Tenancy.Domain.Settings.MinorRegistrationConsent;
using MinorRegistrationConsent = SportsPlatform.Modules.Tenancy.Contracts.Settings.MinorRegistrationConsent;

namespace SportsPlatform.Modules.Tenancy.Features.Settings;

/// <summary><see cref="ITenantSettings"/> over the scope's tenant (query filter and RLS).</summary>
internal sealed class TenantSettingsReader(TenancyDbContext context) : ITenantSettings
{
    public async Task<MinorRegistrationConsent> GetMinorRegistrationConsentAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var consent = await SettingsOf(tenantId).Select(s => (DomainConsent?)s.MinorRegistrationConsent).SingleOrDefaultAsync(cancellationToken)
            ?? throw Missing(tenantId);
        return consent switch
        {
            DomainConsent.Required => MinorRegistrationConsent.Required,
            DomainConsent.Recommended => MinorRegistrationConsent.Recommended,
            DomainConsent.Off => MinorRegistrationConsent.Off,
            _ => throw new ArgumentOutOfRangeException(nameof(tenantId), consent, "An unknown consent setting."),
        };
    }

    public async Task<int> GetStartingSoonMinutesAsync(Guid tenantId, CancellationToken cancellationToken) =>
        await SettingsOf(tenantId).Select(s => (int?)s.StartingSoonMinutes).SingleOrDefaultAsync(cancellationToken) ?? throw Missing(tenantId);

    private IQueryable<TenantSettings> SettingsOf(Guid tenantId) =>
        context.Set<TenantSettings>().AsNoTracking().Where(s => s.TenantId == tenantId);

    // Every tenant gets its settings when it is created; a missing row is a bug, not a default.
    private static InvalidOperationException Missing(Guid tenantId) => new($"Tenant {tenantId} has no settings in the scope's tenant.");
}
