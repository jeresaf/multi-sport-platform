using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.IntegrationTests.Authorization;

/// <summary>
/// A module's scope chain for one resource of <paramref name="type"/>: <paramref name="ancestors"/> above it, nothing for
/// any other; only that resource exists, named "Resource" and its type unless <see cref="Name"/> says otherwise.
/// </summary>
internal sealed class FakeScopeChain(AssignmentScope type, Guid resourceId, params ScopeRef[] ancestors) : IScopeChainProvider
{
    public AssignmentScope ResourceType => type;

    public Task<IReadOnlyList<ScopeRef>> GetAncestorsAsync(Guid resourceId1, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScopeRef>>(resourceId1 == resourceId ? ancestors : []);

    public Task<bool> ExistsAsync(Guid resourceId1, CancellationToken cancellationToken) => Task.FromResult(resourceId1 == resourceId);

    public string Name { get; init; } = $"Resource {type}";

    public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(
            resourceIds.Contains(resourceId) ? new Dictionary<Guid, string> { [resourceId] = Name } : []);
}
