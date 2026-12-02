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
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.UpdatePlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.GetTeamPolicy;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.UpdateTeamPolicy;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>
/// Team Operations: who plays and works for which team, over time (docs/architecture/modules.md; S08). Every table is
/// tenant-owned. S08-T1a: player memberships (create, current or past, with the move; a team's list and one membership); S08-T1b: suspend, reinstate, end and update; the team rules (<c>team_policies</c>).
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
        services.AddScoped<MembershipRules>();
        services.AddScoped<CreatePlayerMembershipHandler>();
        services.AddScoped<UpdatePlayerMembershipHandler>();
        services.AddScoped<GetTeamPolicyHandler>();
        services.AddScoped<UpdateTeamPolicyHandler>();
        services.AddScoped<ChangePlayerMembershipStatusHandler>();
        services.AddScoped<GetPlayerMembershipHandler>();
        services.AddScoped<ListPlayerMembershipsHandler>();
        services.AddSingleton<IValidator<CreatePlayerMembershipRequest>, CreatePlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<ListPlayerMembershipsRequest>, ListPlayerMembershipsRequestValidator>();
        services.AddSingleton<IValidator<SuspendPlayerMembershipRequest>, SuspendPlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<ReinstatePlayerMembershipRequest>, ReinstatePlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<EndPlayerMembershipRequest>, EndPlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<UpdatePlayerMembershipRequest>, UpdatePlayerMembershipRequestValidator>();
        services.AddSingleton<IValidator<UpdateTeamPolicyRequest>, UpdateTeamPolicyRequestValidator>();
    }

    public void MapEndpoints(ApiEndpointGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var memberships = PlayerMembershipsEndpoints.Group(groups.Admin);
        CreatePlayerMembershipEndpoint.Map(memberships);
        ListPlayerMembershipsEndpoint.Map(memberships);
        GetPlayerMembershipEndpoint.Map(memberships);
        UpdatePlayerMembershipEndpoint.Map(memberships);
        ChangePlayerMembershipStatusEndpoints.Map(memberships);

        var policies = TeamPoliciesEndpoints.Group(groups.Admin);
        GetTeamPolicyEndpoint.Map(policies);
        UpdateTeamPolicyEndpoint.Map(policies);
    }
}
