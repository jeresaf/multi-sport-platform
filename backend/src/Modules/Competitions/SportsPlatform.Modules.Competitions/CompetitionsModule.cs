using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.Competitions.Contracts.Rosters;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ChangeCompetitionStatus;
using SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitionStatusChanges;
using SportsPlatform.Modules.Competitions.Features.Competitions.Logo;
using SportsPlatform.Modules.Competitions.Features.Competitions.PublicCompetitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.TeamCandidates;
using SportsPlatform.Modules.Competitions.Features.Competitions.UpdateCompetition;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions.AmendEditionRules;
using SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;
using SportsPlatform.Modules.Competitions.Features.Editions.CreateEdition;
using SportsPlatform.Modules.Competitions.Features.Editions.CreateSingleContestEdition;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEditionRules;
using SportsPlatform.Modules.Competitions.Features.Editions.UpdateEdition;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;
using SportsPlatform.Modules.Competitions.Features.Registrations.EnterTeam;
using SportsPlatform.Modules.Competitions.Features.Registrations.EntrantCandidates;
using SportsPlatform.Modules.Competitions.Features.Registrations.GetRegistration;
using SportsPlatform.Modules.Competitions.Features.Registrations.ListRegistrations;
using SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;
using SportsPlatform.Modules.Competitions.Features.Rosters;
using SportsPlatform.Modules.Competitions.Features.Rosters.Eligibility;
using SportsPlatform.Modules.Competitions.Features.Rosters.Entries;
using SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Competitions.Seed.Demo;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions;

/// <summary>
/// Competitions: competitions, their editions with frozen rules, entrants, rosters, eligibility and structure
/// (docs/architecture/modules.md; S09). Every table is tenant-owned. S09-T1a: competitions (create, update, lifecycle,
/// logo, the directory, one competition and its history); S09-T1b: the <c>COMPETITION</c> scope chain; S09-T2b:
/// editions with draft rules and <c>MAX_ACTIVE_EDITIONS</c>; S09-T2c: the edition's lifecycle, frozen and amended rules
/// and their events; S09-T3a: direct entry, the competition's decisions on registrations, their reads and events; S09-T5a: draws and
/// the structure they make, with its reads; S10-T5a: the public reads of competitions and their editions.
/// </summary>
public sealed class CompetitionsModule : IModule
{
    public const string SchemaName = "competition";

    public string Name => "Competitions";

    public string Schema => SchemaName;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<CompetitionsDbContext>(configuration, Schema);

        services.AddScoped<IScopeChainProvider, CompetitionScopeChain>();
        services.AddScoped<CompetitionImageUrls>();
        services.AddScoped<CreateCompetitionHandler>();
        services.AddScoped<UpdateCompetitionHandler>();
        services.AddScoped<ChangeCompetitionStatusHandler>();
        services.AddScoped<GetCompetitionHandler>();
        services.AddScoped<ListCompetitionsHandler>();
        services.AddScoped<ListCompetitionStatusChangesHandler>();
        services.AddScoped<PublicCompetitionsHandler>();
        services.AddSingleton<IValidator<ListPublicCompetitionsRequest>, ListPublicCompetitionsRequestValidator>();
        services.AddScoped<SetCompetitionLogoHandler>();
        services.AddScoped<RemoveCompetitionLogoHandler>();
        services.AddSingleton<IValidator<CreateCompetitionRequest>, CreateCompetitionRequestValidator>();
        services.AddSingleton<IValidator<UpdateCompetitionRequest>, UpdateCompetitionRequestValidator>();
        services.AddSingleton<IValidator<ChangeCompetitionStatusRequest>, ChangeCompetitionStatusRequestValidator>();
        services.AddSingleton<IValidator<ListCompetitionsRequest>, ListCompetitionsRequestValidator>();

        services.AddScoped<EditionRulesResolver>();
        services.AddQuotaUsage<EditionCount>(EditionCount.Code);
        services.AddScoped<CreateEditionHandler>();
        services.AddScoped<CreateSingleContestEditionHandler>();
        services.AddSingleton<IValidator<CreateSingleContestEditionRequest>, CreateSingleContestEditionRequestValidator>();
        services.AddScoped<UpdateEditionHandler>();
        services.AddScoped<GetEditionHandler>();
        services.AddSingleton<IValidator<CreateEditionBody>, CreateEditionBodyValidator>();
        services.AddSingleton<IValidator<UpdateEditionBody>, UpdateEditionBodyValidator>();
        services.AddScoped<ChangeEditionStatusHandler>();
        services.AddScoped<AmendEditionRulesHandler>();
        services.AddScoped<GetEditionRulesHandler>();
        services.AddSingleton<IValidator<ChangeEditionRegistrationRequest>, ChangeEditionRegistrationRequestValidator>();
        services.AddSingleton<IValidator<CancelEditionRequest>, CancelEditionRequestValidator>();
        services.AddSingleton<IValidator<StartEditionRequest>, StartEditionRequestValidator>();
        services.AddSingleton<IValidator<AmendEditionRulesBody>, AmendEditionRulesBodyValidator>();
        services.AddDomainEventSubscriber<EditionRulesVersionAdded, PublishEditionRulesEvents>();
        services.AddDomainEventSubscriber<EditionBecameCancelled, PublishEditionCancelled>();

        services.AddScoped<RegistrationReader>();
        services.AddScoped<GetRegistrationHandler>();
        services.AddScoped<ListRegistrationsHandler>();
        services.AddScoped<EnterTeamHandler>();
        services.AddScoped<DecideRegistrationHandler>();
        services.AddSingleton<IValidator<ListRegistrationsRequest>, ListRegistrationsRequestValidator>();
        services.AddSingleton<IValidator<EnterTeamRequest>, EnterTeamRequestValidator>();
        services.AddSingleton<IValidator<RegistrationDecisionRequest>, RegistrationDecisionRequestValidator>();
        services.AddSingleton<IValidator<RegistrationReasonRequest>, RegistrationReasonRequestValidator>();
        services.AddScoped<EntrantCandidatesHandler>();
        services.AddSingleton<IValidator<EntrantCandidatesRequest>, EntrantCandidatesRequestValidator>();
        services.AddScoped<TeamCandidatesHandler>();
        services.AddScoped<TeamRegistrationHandler>();
        services.AddScoped<TeamReadsHandler>();
        services.AddSingleton<IValidator<ApplyForTeamRequest>, ApplyForTeamRequestValidator>();
        services.AddDomainEventSubscriber<RegistrationBecameEntrant, PublishRegistrationEvents>();
        services.AddDomainEventSubscriber<RegistrationEntrantRemoved, PublishRegistrationEvents>();

        services.AddScoped<TenantToday>();
        services.AddScoped<RosterReader>();
        services.AddScoped<RosterEntriesHandler>();
        services.AddScoped<RosterLifecycleHandler>();
        services.AddScoped<RosterEligibility>();
        services.AddScoped<RecheckEligibilityHandler>();
        services.AddScoped<OverrideEligibilityHandler>();
        services.AddScoped<LockAllRostersHandler>();
        services.AddScoped<IRosters, RostersService>();
        services.AddScoped<ICompetitionDirectory, CompetitionDirectory>();
        services.AddScoped<ICompetitionStructure, CompetitionStructureService>();
        services.AddIntegrationEventConsumer<TeamMembershipChanged.V1, MembershipChangedConsumer, CompetitionsDbContext>(
            MembershipChangedConsumer.Name);
        services.AddSingleton<IValidator<OverrideEligibilityRequest>, OverrideEligibilityRequestValidator>();
        services.AddSingleton<IValidator<RosterMoveRequest>, RosterMoveRequestValidator>();
        services.AddSingleton<IValidator<ReturnRosterRequest>, ReturnRosterRequestValidator>();
        services.AddSingleton<IValidator<ReopenRosterRequest>, ReopenRosterRequestValidator>();
        services.AddDomainEventSubscriber<RosterBecameLocked, PublishRosterEvents>();
        services.AddSingleton<IValidator<AddRosterEntryRequest>, AddRosterEntryRequestValidator>();
        services.AddSingleton<IValidator<UpdateRosterEntryRequest>, UpdateRosterEntryRequestValidator>();
        services.AddSingleton<IValidator<RemoveRosterEntryRequest>, RemoveRosterEntryRequestValidator>();
        services.AddDomainEventSubscriber<RegistrationBecameEntrant, CreateRosterOnApproval>();

        services.AddScoped<StructureReader>();
        services.AddScoped<RunDrawHandler>();
        services.AddSingleton<IValidator<RunDrawRequest>, RunDrawRequestValidator>();
        services.AddSingleton<IValidator<OverrideDrawRequest>, OverrideDrawRequestValidator>();
        services.AddScoped<PublishStructureHandler>();
        services.AddSingleton<IValidator<PublishStructureRequest>, PublishStructureRequestValidator>();
        services.AddSingleton<IValidator<ReopenStructureRequest>, ReopenStructureRequestValidator>();
        services.AddDomainEventSubscriber<StructurePublished, PublishStructureEvents>();
        services.AddSeeder<DemoCompetitionSeeder>();
    }

    public void MapEndpoints(ApiEndpointGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var competitions = CompetitionsEndpoints.Group(groups.Admin);
        CreateCompetitionEndpoint.Map(competitions);
        ListCompetitionsEndpoint.Map(competitions);
        GetCompetitionEndpoint.Map(competitions);
        UpdateCompetitionEndpoint.Map(competitions);
        ChangeCompetitionStatusEndpoint.Map(competitions);
        ListCompetitionStatusChangesEndpoint.Map(competitions);
        CompetitionLogoEndpoints.Map(competitions);
        TeamCandidatesEndpoint.Map(competitions);
        PublicCompetitionEndpoints.Map(groups.Public);

        var editions = EditionsEndpoints.Group(competitions);
        CreateEditionEndpoint.Map(editions);
        CreateSingleContestEditionEndpoint.Map(editions);
        GetEditionEndpoint.Map(editions);
        UpdateEditionEndpoint.Map(editions);
        ChangeEditionStatusEndpoints.Map(editions);
        GetEditionRulesEndpoint.Map(editions);
        AmendEditionRulesEndpoint.Map(editions);

        var registrations = RegistrationsEndpoints.Group(editions);
        EnterTeamEndpoint.Map(registrations);
        ListRegistrationsEndpoint.Map(registrations);
        GetRegistrationEndpoint.Map(registrations);
        DecideRegistrationEndpoints.Map(registrations);
        EntrantCandidatesEndpoint.Map(editions);
        RostersEndpoints.MapForCompetition(editions);
        DrawsEndpoints.Map(editions);

        var team = TeamRegistrationsEndpoints.Group(groups.Admin);
        TeamReadsEndpoints.Map(team);
        TeamRegistrationEndpoints.Map(team);
        RostersEndpoints.MapForTeam(team);
    }
}
