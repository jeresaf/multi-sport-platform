namespace SportsPlatform.Modules.Tenancy.Contracts.Tenants;

/// <summary>How the modules' DEMO seeders find the tenant of their data.</summary>
public static class DemoTenants
{
    /// <summary>
    /// The demo tenant's ID while it is <c>ACTIVE</c>; null otherwise: it is skipped until the seeder next runs. A missing
    /// tenant stops the run: <c>tenancy.demo.tenants</c> runs first.
    /// </summary>
    public static async Task<Guid?> FindActiveDemoTenantAsync(
        this ITenantDirectory tenants, string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenants);

        var found = await tenants.GetBySlugAsync(slug, cancellationToken);
        if (found.IsFailure)
        {
            throw new InvalidOperationException(
                $"Demo tenant '{slug}' doesn't exist: tenancy.demo.tenants runs first and creates it ({found.Error.Code}).");
        }

        return found.Value.Status == TenantStatus.Active ? found.Value.Id : null;
    }
}
