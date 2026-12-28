using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Tenancy.Contracts.Subscriptions;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using SportsPlatform.Modules.Tenancy.Domain.Domains;
using SportsPlatform.Modules.Tenancy.Domain.Plans;
using SportsPlatform.Modules.Tenancy.Domain.Settings;
using SportsPlatform.Modules.Tenancy.Domain.Sports;
using SportsPlatform.Modules.Tenancy.Domain.Subscriptions;
using SportsPlatform.Modules.Tenancy.Domain.Tenants;
using SportsPlatform.Modules.Tenancy.Infrastructure;

namespace SportsPlatform.IntegrationTests.Tenancy;

/// <summary>Tenants for the Tenancy tests, from docs/product/pilot-customer.md.</summary>
internal static class TenantTestData
{
    public const string TenantsPath = "/api/platform/v1/tenants";

    public static readonly Guid StaffId = new("0192a1b2-0000-7000-8000-00000000b001");

    /// <summary>A valid create body for <paramref name="slug"/>, with <paramref name="changes"/> applied (null removes a field).</summary>
    public static Dictionary<string, object?> CreateBody(string slug = "kmsa", params (string Field, object? Value)[] changes)
    {
        var body = new Dictionary<string, object?>
        {
            ["slug"] = slug,
            ["legalName"] = "Kampala Metro Sports Association Limited",
            ["displayName"] = "Kampala Metro Sports Association",
            ["countryCode"] = "UG",
            ["timeZone"] = "Africa/Kampala",
            ["defaultLocale"] = "en-UG",
            ["currencyCode"] = "UGX",
        };
        foreach (var (field, value) in changes)
        {
            if (value is null)
            {
                body.Remove(field);
            }
            else
            {
                body[field] = value;
            }
        }

        return body;
    }

    /// <summary>The days of the period a non-provisioning test tenant gets: <see cref="SubscriptionStatus.Active"/> on the test clock's date.</summary>
    public static readonly DateOnly PeriodStartsOn = new(2026, 1, 1);

    /// <inheritdoc cref="PeriodStartsOn"/>
    public static readonly DateOnly PeriodEndsOn = new(2027, 12, 31);

    /// <summary>
    /// A tenant saved straight through the module's DbContext, moved to <paramref name="status"/>, with its platform
    /// subdomain <c>&lt;slug&gt;.localhost</c> (unless the overload says otherwise), default settings and, unless it is
    /// <c>PROVISIONING</c>, a STANDARD period from <see cref="PeriodStartsOn"/> to <see cref="PeriodEndsOn"/>, so an
    /// <c>ACTIVE</c> one has full access (S04 D18); under the new tenant, like the handlers, because its status history,
    /// settings and periods are tenant-owned.
    /// </summary>
    public static Task<Guid> SaveTenantAsync(IServiceProvider services, string slug, TenantStatus status, CancellationToken cancellationToken) =>
        SaveTenantAsync(services, slug, status, publicEnabled: false, withDomain: true, cancellationToken);

    /// <summary>As the first overload; <paramref name="withDomain"/> false leaves the tenant without a domain.</summary>
    public static Task<Guid> SaveTenantAsync(
        IServiceProvider services, string slug, TenantStatus status, bool publicEnabled, bool withDomain, CancellationToken cancellationToken) =>
        SaveTenantAsync(services, slug, status, publicEnabled, withDomain, withSubscription: true, cancellationToken);

    /// <summary>As the first overload; <paramref name="withSubscription"/> false leaves the tenant without a period.</summary>
    public static async Task<Guid> SaveTenantAsync(
        IServiceProvider services,
        string slug,
        TenantStatus status,
        bool publicEnabled,
        bool withDomain,
        bool withSubscription,
        CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var now = new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);
        var profile = new TenantProfile($"{slug} Sports Council", $"{slug} Sports", "UG");
        var tenant = Tenant.Create(slug, profile, SystemActor.Instance, now);
        if (status != TenantStatus.Provisioning)
        {
            tenant.Activate(SystemActor.Instance, now).IsSuccess.ShouldBeTrue();
        }

        if (status == TenantStatus.Suspended)
        {
            tenant.Suspend("Season fees outstanding", SystemActor.Instance, now).IsSuccess.ShouldBeTrue();
        }
        else if (status == TenantStatus.Archived)
        {
            tenant.Archive("Council merged into another association", SystemActor.Instance, now).IsSuccess.ShouldBeTrue();
        }

        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.Id);
        context.Add(tenant);
        context.Add(TenantSettings.Create(tenant.Id, TenantSettingsValues.Defaults("Africa/Kampala", "en", "UGX", publicEnabled)));
        if (withDomain)
        {
            context.Add(TenantDomain.PlatformSubdomain(tenant.Id, slug, "localhost"));
        }

        if (withSubscription && status != TenantStatus.Provisioning)
        {
            context.Add(SubscriptionPeriod.Create(
                TenancyPlans.Standard.Code, SubscriptionKind.Paid, PeriodStartsOn, PeriodEndsOn,
                SubscriptionPeriod.DefaultExpiringWindowDays, SubscriptionPeriod.DefaultGraceDays));
        }

        await context.SaveChangesAsync(cancellationToken);
        return tenant.Id;
    }

    /// <summary>Sets a tenant's <c>minor_registration_consent</c> directly (the test's starting point), under that tenant.</summary>
    public static Task SetMinorRegistrationConsentAsync(
        IServiceProvider services, Guid tenantId, MinorRegistrationConsent consent, CancellationToken cancellationToken) =>
        SetSettingsAsync(services, tenantId, values => values with { MinorRegistrationConsent = consent }, cancellationToken);

    /// <summary>Changes a tenant's <c>starting_soon_minutes</c> (the test's starting point), under that tenant.</summary>
    public static Task SetStartingSoonMinutesAsync(IServiceProvider services, Guid tenantId, int minutes, CancellationToken cancellationToken) =>
        SetSettingsAsync(services, tenantId, values => values with { StartingSoonMinutes = minutes }, cancellationToken);

    private static async Task SetSettingsAsync(
        IServiceProvider services, Guid tenantId, Func<TenantSettingsValues, TenantSettingsValues> change, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var settings = await context.Set<TenantSettings>().SingleAsync(s => s.TenantId == tenantId, cancellationToken);
        settings.Update(change(settings.Values));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Shows a tenant's public site (the test's starting point), under that tenant.</summary>
    public static async Task EnablePublicSiteAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var settings = await context.Set<TenantSettings>().SingleAsync(s => s.TenantId == tenantId, cancellationToken);
        settings.Update(settings.Values with { PublicEnabled = true });
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>A tenant's settings, read under that tenant (they are tenant-owned).</summary>
    public static async Task<TenantSettings> SettingsAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Set<TenantSettings>().AsNoTracking()
            .SingleAsync(s => s.TenantId == tenantId, cancellationToken);
    }

    /// <summary>A tenant's status history, read under that tenant (it is tenant-owned).</summary>
    public static async Task<List<TenantStatusChange>> HistoryAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        return await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Set<TenantStatusChange>().AsNoTracking()
            .Where(c => c.TenantId == tenantId).OrderBy(c => c.OccurredAt).ThenBy(c => c.Id).ToListAsync(cancellationToken);
    }

    public static async Task<List<OutboxMessage>> OutboxAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Set<OutboxMessage>().AsNoTracking()
            .OrderBy(m => m.Sequence).ToListAsync(cancellationToken);
    }

    /// <summary>A tenant's status and version, read straight from the module's DbContext.</summary>
    public static async Task<TenantState> TenantAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var tenant = await context.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenantId, cancellationToken);
        var version = await context.Set<Tenant>().AsNoTracking().Where(t => t.Id == tenantId)
            .Select(t => EF.Property<uint>(t, AuditColumns.Version)).SingleAsync(cancellationToken);
        return new(tenant.Status, version);
    }

    public static async Task<List<TenantDomain>> DomainsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Set<TenantDomain>().AsNoTracking()
            .OrderBy(d => d.Host).ToListAsync(cancellationToken);
    }

    public static async Task<int> TenantCountAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TenancyDbContext>().Set<Tenant>().CountAsync(cancellationToken);
    }

    /// <summary>
    /// A period of the tenant on <paramref name="planCode"/> (STANDARD by default) from <paramref name="startsOn"/> to
    /// <paramref name="endsOn"/> with the default windows, cancelled by the platform when <paramref name="cancelReason"/>
    /// is given; saved under that tenant.
    /// </summary>
    public static async Task<Guid> SavePeriodAsync(
        IServiceProvider services, Guid tenantId, DateOnly startsOn, DateOnly endsOn, CancellationToken cancellationToken,
        string? cancelReason = null, string? planCode = null)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var period = SubscriptionPeriod.Create(
            planCode ?? TenancyPlans.Standard.Code, SubscriptionKind.Paid, startsOn, endsOn,
            SubscriptionPeriod.DefaultExpiringWindowDays, SubscriptionPeriod.DefaultGraceDays);
        if (cancelReason is not null)
        {
            period.Cancel(cancelReason, new UserActor(StaffId), new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
        }

        context.Add(period);
        await context.SaveChangesAsync(cancellationToken);
        return period.Id;
    }

    /// <summary>
    /// Enables <paramref name="variant"/> for the tenant (S05 D19), by the platform's staff member, without the quota
    /// check or the audit of <c>tenant.sport.enable</c>; saved under that tenant.
    /// </summary>
    public static async Task<Guid> EnableSportAsync(IServiceProvider services, Guid tenantId, string variant, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var sport = TenantSport.Enable(variant, new UserActor(StaffId), new DateTimeOffset(2026, 10, 1, 8, 0, 0, TimeSpan.Zero));
        context.Add(sport);
        await context.SaveChangesAsync(cancellationToken);
        return sport.Id;
    }

    /// <summary>Disables the tenant's enabled <paramref name="variant"/> (S05 D12), by the platform's staff member, without the audit.</summary>
    public static async Task DisableSportAsync(IServiceProvider services, Guid tenantId, string variant, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var sport = await context.Set<TenantSport>().SingleAsync(s => s.Variant == variant && s.DisabledAt == null, cancellationToken);
        sport.Disable("End of the schools season", new UserActor(StaffId), new DateTimeOffset(2026, 10, 2, 8, 0, 0, TimeSpan.Zero));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Changes a saved tenant through its domain methods, under that tenant (its status history is tenant-owned).</summary>
    public static async Task ChangeAsync(IServiceProvider services, Guid tenantId, Action<Tenant> change, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
        var tenant = await context.Set<Tenant>().Include(t => t.StatusHistory).SingleAsync(t => t.Id == tenantId, cancellationToken);
        change(tenant);
        await context.SaveChangesAsync(cancellationToken);
    }
}

internal sealed record TenantState(TenantStatus Status, uint Version);
