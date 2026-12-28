using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure;

/// <summary>The Match Operations module's unit of work: schema <c>operations</c> (ADR-0001, S10 D1).</summary>
public sealed class MatchOperationsDbContext(DbContextOptions<MatchOperationsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, MatchOperationsModule.SchemaName, tenantContext)
{
    protected override Error ConcurrencyConflictError => MatchOperationsErrors.ContestConcurrencyConflict;

    /// <summary>The fixture rules and a lineup have their own; everything else is a contest's.</summary>
    protected override Error ConcurrencyConflictErrorFor(IReadOnlyList<EntityEntry> entries) =>
        entries.Any(entry => entry.Entity is FixturePolicy) ? MatchOperationsErrors.FixturePolicyConcurrencyConflict
        : entries.Any(entry => entry.Entity is ContestLineup or ContestLineupPlayer or ContestLineupStaff) ? MatchOperationsErrors.LineupConcurrencyConflict
        : ConcurrencyConflictError;

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MatchOperationsDbContext).Assembly);
}
