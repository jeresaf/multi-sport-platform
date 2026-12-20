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
        // Every tenant gets its settings when it is created; a missing row is a bug, not a default.
        var consent = await context.Set<TenantSettings>().AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .Select(s => (DomainConsent?)s.MinorRegistrationConsent)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"Tenant {tenantId} has no settings in the scope's tenant.");
        return consent switch
        {
            DomainConsent.Required => MinorRegistrationConsent.Required,
            DomainConsent.Recommended => MinorRegistrationConsent.Recommended,
            DomainConsent.Off => MinorRegistrationConsent.Off,
            _ => throw new ArgumentOutOfRangeException(nameof(tenantId), consent, "An unknown consent setting."),
        };
    }
}
