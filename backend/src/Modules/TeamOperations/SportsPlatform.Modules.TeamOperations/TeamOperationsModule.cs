using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.Modules.TeamOperations.Features;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ChangePlayerMembershipStatus;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ListPlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>
/// Team Operations: who plays and works for which team, over time (docs/architecture/modules.md; S08). Every table is
/// tenant-owned. S08-T1a: player memberships (create, current or past, with the move; a team's list and one membership); S08-T1b: suspend, reinstate and end.
/// </summary>
public sealed class TeamOperationsModule : IModule
{
    public const string SchemaName = "teamops";

    public string Name => "Team Operations";

    public string Schema => SchemaName;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TeamOperationsDbContext>(configuration, Schema);

        services.AddScoped<TenantToday>();
        services.AddScoped<CreatePlayerMembershipHandler>();
        services.AddScoped<ChangePlayerMembershipStatusHandler>();
        services.AddScoped<GetPlayerMembershipHandler>();
        services.AddScoped<ListPlayerMembershipsHandler>();
        services.AddSingleton<IValidator<CreatePlayerMembershipRequest>, CreatePlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<ListPlayerMembershipsRequest>, ListPlayerMembershipsRequestValidator>();
        services.AddSingleton<IValidator<SuspendPlayerMembershipRequest>, SuspendPlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<ReinstatePlayerMembershipRequest>, ReinstatePlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<EndPlayerMembershipRequest>, EndPlayerMembershipRequestValidator>();
    }

    public void MapEndpoints(ApiEndpointGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var memberships = PlayerMembershipsEndpoints.Group(groups.Admin);
        CreatePlayerMembershipEndpoint.Map(memberships);
        ListPlayerMembershipsEndpoint.Map(memberships);
        GetPlayerMembershipEndpoint.Map(memberships);
        ChangePlayerMembershipStatusEndpoints.Map(memberships);
    }
}
