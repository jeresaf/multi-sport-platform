namespace SportsPlatform.Modules.Tenancy.Contracts.Settings;

/// <summary>
/// Whether a guardian's consent is needed before a minor is registered for a competition (the tenant's
/// <c>minor_registration_consent</c>, Q11, ADR-0015: the tenant decides).
/// </summary>
public enum MinorRegistrationConsent
{
    Required,
    Recommended,
    Off,
}

/// <summary>
/// The tenant settings other modules decide by (S09 D16). The settings are tenant-owned, so call after the scope's
/// tenant is set. The caller checks its own action; this read checks none.
/// </summary>
public interface ITenantSettings
{
    /// <summary>The tenant's <c>minor_registration_consent</c>.</summary>
    Task<MinorRegistrationConsent> GetMinorRegistrationConsentAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// The tenant's <c>starting_soon_minutes</c>: how long before its planned start a contest is said to start soon (S11 D23).
    /// </summary>
    Task<int> GetStartingSoonMinutesAsync(Guid tenantId, CancellationToken cancellationToken);
}
