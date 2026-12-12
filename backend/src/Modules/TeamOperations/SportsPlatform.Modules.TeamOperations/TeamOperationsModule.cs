using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain;
using SportsPlatform.Modules.TeamOperations.Features;
using SportsPlatform.Modules.TeamOperations.Features.Candidates;
using SportsPlatform.Modules.TeamOperations.Features.Candidates.ListPlayerCandidates;
using SportsPlatform.Modules.TeamOperations.Features.Candidates.ListStaffCandidates;
using SportsPlatform.Modules.TeamOperations.Features.Members;
using SportsPlatform.Modules.TeamOperations.Features.PersonMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PersonMemberships.ListPersonMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ChangePlayerMembershipStatus;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.GetPlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.ListPlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.UpdatePlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ChangeStaffAssignmentStatus;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.CreateStaffAssignment;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.GetStaffAssignment;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ListStaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.GetTeamPolicy;
using SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.UpdateTeamPolicy;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.TeamOperations.Seed.Demo;

namespace SportsPlatform.Modules.TeamOperations;

/// <summary>
/// Team Operations: who plays and works for which team, over time (docs/architecture/modules.md; S08). Every table is
/// tenant-owned. S08-T1a: player memberships (create, current or past, with the move; a team's list and one membership); S08-T1b: suspend, reinstate, end and update; the team rules (<c>team_policies</c>); S08-T2: staff assignments; S08-T4a: <c>ITeamMembers</c> and <c>TeamMembershipChanged</c>; S08-T4b: the candidate searches and a person's memberships; S08-T6a: the DEMO memberships seeder.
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
        services.AddScoped<ITeamMembers, TeamMembers>();
        services.AddDomainEventSubscriber<MembershipChangedDomainEvent, PublishTeamMembershipChanged>();
        services.AddScoped<PlayerCandidatesHandler>();
        services.AddScoped<StaffCandidatesHandler>();
        services.AddScoped<PersonMembershipsHandler>();
        services.AddSingleton<IValidator<PlayerCandidatesRequest>, PlayerCandidatesRequestValidator>();
        services.AddSingleton<IValidator<StaffCandidatesRequest>, StaffCandidatesRequestValidator>();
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
        services.AddScoped<CreateStaffAssignmentHandler>();
        services.AddScoped<ChangeStaffAssignmentStatusHandler>();
        services.AddScoped<GetStaffAssignmentHandler>();
        services.AddScoped<ListStaffAssignmentsHandler>();
        services.AddSingleton<IValidator<CreateStaffAssignmentRequest>, CreateStaffAssignmentRequestValidator>();
        services.AddSingleton<IValidator<ListStaffAssignmentsRequest>, ListStaffAssignmentsRequestValidator>();
        services.AddSingleton<IValidator<SuspendStaffAssignmentRequest>, SuspendStaffAssignmentRequestValidator>();
        services.AddSingleton<IValidator<ReinstateStaffAssignmentRequest>, ReinstateStaffAssignmentRequestValidator>();
        services.AddSingleton<IValidator<EndStaffAssignmentRequest>, EndStaffAssignmentRequestValidator>();
        services.AddSingleton<IValidator<UpdateTeamPolicyRequest>, UpdateTeamPolicyRequestValidator>();
        services.AddSeeder<DemoMembershipSeeder>();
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

        var staff = StaffAssignmentsEndpoints.Group(groups.Admin);
        CreateStaffAssignmentEndpoint.Map(staff);
        ListStaffAssignmentsEndpoint.Map(staff);
        GetStaffAssignmentEndpoint.Map(staff);
        ChangeStaffAssignmentStatusEndpoints.Map(staff);

        var candidates = CandidatesEndpoints.Group(groups.Admin);
        PlayerCandidatesEndpoint.Map(candidates);
        StaffCandidatesEndpoint.Map(candidates);

        PersonMembershipsEndpoint.Map(PersonMembershipsEndpoints.Group(groups.Admin));

        var policies = TeamPoliciesEndpoints.Group(groups.Admin);
        GetTeamPolicyEndpoint.Map(policies);
        UpdateTeamPolicyEndpoint.Map(policies);
    }
}
