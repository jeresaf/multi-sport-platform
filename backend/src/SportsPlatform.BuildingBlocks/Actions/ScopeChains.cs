namespace SportsPlatform.BuildingBlocks.Actions;

/// <summary>
/// The scope chain providers of the modules, one per resource type (the Host refuses to start with two for one type,
/// <see cref="Validate"/>). A resource whose type has no provider is its own whole chain.
/// </summary>
public sealed class ScopeChains(IEnumerable<IScopeChainProvider> providers)
{
    private readonly IReadOnlyList<IScopeChainProvider> _providers = [.. providers];

    /// <summary>The resource and the scopes above it in the request's tenant.</summary>
    public async Task<IReadOnlySet<ScopeRef>> ChainAsync(ScopeRef resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var chain = new HashSet<ScopeRef> { resource };
        if (_providers.SingleOrDefault(provider => provider.ResourceType == resource.Type) is { } provider)
        {
            chain.UnionWith(await provider.GetAncestorsAsync(resource.Id, cancellationToken));
        }

        return chain;
    }

    /// <summary>
    /// Whether a role can be assigned at the resource: its type's provider knows it in the request's tenant. A type no
    /// module provides has no resource a role can be assigned at yet (owner, S08-T3a).
    /// </summary>
    public async Task<bool> ExistsAsync(ScopeRef resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resource);
        return _providers.SingleOrDefault(provider => provider.ResourceType == resource.Type) is { } provider
            && await provider.ExistsAsync(resource.Id, cancellationToken);
    }

    /// <summary>
    /// The names of the resources in the request's tenant, one call per resource type: each type's provider names its
    /// own; a resource its provider doesn't know, or of a type no module provides, is left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<ScopeRef, string>> NamesAsync(IEnumerable<ScopeRef> resources, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var names = new Dictionary<ScopeRef, string>();
        foreach (var group in resources.Distinct().GroupBy(resource => resource.Type))
        {
            if (_providers.SingleOrDefault(provider => provider.ResourceType == group.Key) is not { } provider)
            {
                continue;
            }

            var named = await provider.GetNamesAsync([.. group.Select(resource => resource.Id)], cancellationToken);
            foreach (var (id, name) in named)
            {
                names[new ScopeRef(group.Key, id)] = name;
            }
        }

        return names;
    }

    /// <summary>One violation per resource type that has more than one provider.</summary>
    public static IReadOnlyList<string> Validate(IEnumerable<IScopeChainProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        return [.. providers
            .GroupBy(provider => provider.ResourceType)
            .Where(group => group.Count() > 1)
            .Select(group => $"Resource type {ToConstant(group.Key)} has {group.Count()} scope chain providers: " +
                string.Join(", ", group.Select(provider => provider.GetType().Name)) + ".")];
    }

    /// <summary><c>Contest</c> → <c>CONTEST</c>, as the catalogues write scope types.</summary>
    private static string ToConstant(AssignmentScope type) => type.ToString().ToUpperInvariant();
}
