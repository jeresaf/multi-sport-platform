using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;

namespace SportsPlatform.Modules.TeamOperations.Infrastructure;

/// <summary>The Team Operations module's unit of work: schema <c>teamops</c> (ADR-0001).</summary>
public sealed class TeamOperationsDbContext(DbContextOptions<TeamOperationsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, TeamOperationsModule.SchemaName, tenantContext)
{
    protected override Error ConcurrencyConflictError => TeamOperationsErrors.PlayerMembershipConcurrencyConflict;

    /// <summary>The conflict of the aggregate root whose version failed (S08 D12): <see cref="TeamOperationsConcurrencyConflicts"/>.</summary>
    protected override Error ConcurrencyConflictErrorFor(IReadOnlyList<EntityEntry> entries) =>
        entries.Select(entry => TeamOperationsConcurrencyConflicts.For(entry.Metadata.ClrType)).FirstOrDefault(error => error is not null)
            ?? ConcurrencyConflictError;

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TeamOperationsDbContext).Assembly);
}

/// <summary>
/// Each Team Operations aggregate root's conflict code (S08 D12), in one place: a lost update answers the code of the
/// root whose version failed. A test fails for a root mapped in <see cref="TeamOperationsDbContext"/> without a code here.
/// </summary>
public static class TeamOperationsConcurrencyConflicts
{
    /// <summary>The conflict of an entity of <paramref name="type"/> when it is an aggregate root of the module; otherwise null.</summary>
    public static Error? For(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == typeof(PlayerMembership))
        {
            return TeamOperationsErrors.PlayerMembershipConcurrencyConflict;
        }

        if (type == typeof(StaffAssignment))
        {
            return TeamOperationsErrors.StaffAssignmentConcurrencyConflict;
        }

        return type == typeof(TeamPolicy) ? TeamOperationsErrors.TeamPolicyConcurrencyConflict : null;
    }
}
