using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GenerateFixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>
/// Match Operations: individual contests, from fixture to official result (docs/architecture/modules.md; S10). Every table
/// is tenant-owned. S10-T1b1: contests and their participants, and generating draft fixtures from a published structure.
/// </summary>
public sealed class MatchOperationsModule : IModule
{
    public const string SchemaName = "operations";

    public string Name => "Match Operations";

    public string Schema => SchemaName;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MatchOperationsDbContext>(configuration, Schema);

        services.AddScoped<GenerateFixturesHandler>();
    }

    public void MapEndpoints(ApiEndpointGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        GenerateFixturesEndpoint.Map(FixturesEndpoints.Group(groups.Admin));
    }
}
