namespace SportsPlatform.BuildingBlocks.Actions;

/// <summary>
/// The scope chain of one resource type (docs/architecture/authorization.md, "Roles and scopes"), implemented by the
/// module that owns the resource (from S06): given a contest, its competition and participating teams, and so on. The
/// evaluator grants a tenant action on a resource when an assignment's scope is the resource itself or one of these.
/// </summary>
public interface IScopeChainProvider
{
    /// <summary>
    /// The resource type this provider answers for; one provider per type (<see cref="ScopeChains"/>, checked when the
    /// Host starts).
    /// </summary>
    AssignmentScope ResourceType { get; }

    /// <summary>
    /// The scopes above the resource in the request's tenant (not the resource itself, not the tenant); empty for a
    /// resource that is unknown there.
    /// </summary>
    Task<IReadOnlyList<ScopeRef>> GetAncestorsAsync(Guid resourceId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a role can be assigned at the resource (S08 D14): it is in the request's tenant and its module still lets
    /// work be done on it (a team that isn't archived). Identity asks before assigning or inviting at this scope.
    /// </summary>
    Task<bool> ExistsAsync(Guid resourceId, CancellationToken cancellationToken);

    /// <summary>
    /// How people name the resources among <paramref name="resourceIds"/> in the request's tenant, whatever their state
    /// (S08-T5d3): a team's current name with its category ("Kisaasi Kestrels FC Senior Men"), so two teams of one club
    /// read apart. Unknown IDs are left out. Identity names an invitation's scoped roles with it; the caller checks its
    /// own action.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> resourceIds, CancellationToken cancellationToken);
}
