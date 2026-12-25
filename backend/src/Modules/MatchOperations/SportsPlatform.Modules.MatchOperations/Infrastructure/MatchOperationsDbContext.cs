using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;

namespace SportsPlatform.Modules.MatchOperations.Infrastructure;

/// <summary>The Match Operations module's unit of work: schema <c>operations</c> (ADR-0001, S10 D1).</summary>
public sealed class MatchOperationsDbContext(DbContextOptions<MatchOperationsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, MatchOperationsModule.SchemaName, tenantContext)
{
    /// <summary>The contest is the module's only versioned aggregate root so far (T2b adds the fixture policy).</summary>
    protected override Error ConcurrencyConflictError => MatchOperationsErrors.ContestConcurrencyConflict;

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MatchOperationsDbContext).Assembly);
}
