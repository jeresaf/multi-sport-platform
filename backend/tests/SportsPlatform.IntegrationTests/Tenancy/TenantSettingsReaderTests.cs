using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Settings;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using DomainConsent = SportsPlatform.Modules.Tenancy.Domain.Settings.MinorRegistrationConsent;
using MinorRegistrationConsent = SportsPlatform.Modules.Tenancy.Contracts.Settings.MinorRegistrationConsent;

namespace SportsPlatform.IntegrationTests.Tenancy;

/// <summary><see cref="ITenantSettings"/> (S09 D16): the tenant's own setting, under the scope's tenant.</summary>
public sealed class TenantSettingsReaderTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task The_minor_registration_consent_is_the_tenant_s_own()
    {
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        await TenantTestData.SetMinorRegistrationConsentAsync(App.Services, elssc, DomainConsent.Required, Ct);

        (await ConsentAsync(kmsa)).ShouldBe(MinorRegistrationConsent.Recommended);
        (await ConsentAsync(elssc)).ShouldBe(MinorRegistrationConsent.Required);
    }

    private async Task<MinorRegistrationConsent> ConsentAsync(Guid tenantId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<ITenantSettings>().GetMinorRegistrationConsentAsync(tenantId, Ct);
    }
}
