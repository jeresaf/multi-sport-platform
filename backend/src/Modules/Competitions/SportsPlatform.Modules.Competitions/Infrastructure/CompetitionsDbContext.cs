using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;

namespace SportsPlatform.Modules.Competitions.Infrastructure;

/// <summary>The Competitions module's unit of work: schema <c>competition</c> (ADR-0001, S09 D1).</summary>
public sealed class CompetitionsDbContext(DbContextOptions<CompetitionsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, CompetitionsModule.SchemaName, tenantContext)
{
    protected override Error ConcurrencyConflictError => CompetitionsErrors.CompetitionConcurrencyConflict;

    /// <summary>The conflict of the aggregate root whose version failed (S09 D1): <see cref="CompetitionsConcurrencyConflicts"/>.</summary>
    protected override Error ConcurrencyConflictErrorFor(IReadOnlyList<EntityEntry> entries) =>
        entries.Select(entry => CompetitionsConcurrencyConflicts.For(entry.Metadata.ClrType)).FirstOrDefault(error => error is not null)
            ?? ConcurrencyConflictError;

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CompetitionsDbContext).Assembly);
}

/// <summary>
/// Each Competitions aggregate root's conflict code (S09 D1), in one place: a lost update answers the code of the root
/// whose version failed. A test fails for a root mapped in <see cref="CompetitionsDbContext"/> without a code here.
/// </summary>
public static class CompetitionsConcurrencyConflicts
{
    /// <summary>The conflict of an entity of <paramref name="type"/> when it is an aggregate root of the module; otherwise null.</summary>
    public static Error? For(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == typeof(Competition))
        {
            return CompetitionsErrors.CompetitionConcurrencyConflict;
        }

        if (type == typeof(Edition))
        {
            return CompetitionsErrors.EditionConcurrencyConflict;
        }

        if (type == typeof(Registration))
        {
            return CompetitionsErrors.RegistrationConcurrencyConflict;
        }

        return type == typeof(Roster) ? CompetitionsErrors.RosterConcurrencyConflict : null;
    }
}
