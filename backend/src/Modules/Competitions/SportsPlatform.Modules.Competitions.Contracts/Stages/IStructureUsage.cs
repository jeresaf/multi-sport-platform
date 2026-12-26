namespace SportsPlatform.Modules.Competitions.Contracts.Stages;

/// <summary>
/// Whether an edition's published structure is in use downstream, so it can't be reopened (S10 D15). Match Operations,
/// which owns the contests, implements it: Competitions doesn't reference that module, as Tenancy with <c>IQuotaUsage</c>.
/// Call it after the scope's tenant is set.
/// </summary>
public interface IStructureUsage
{
    /// <summary>
    /// The advisory lock every command that puts a structure of the tenant in use holds until it commits. Take it on the
    /// caller's transaction before <see cref="IsInUseAsync"/>: the answer then holds until that transaction ends.
    /// </summary>
    string LockKeyOf(Guid tenantId);

    /// <summary>Whether the scope's tenant's edition has a published contest that isn't cancelled. Drafts don't count.</summary>
    Task<bool> IsInUseAsync(Guid editionId, CancellationToken cancellationToken);
}
