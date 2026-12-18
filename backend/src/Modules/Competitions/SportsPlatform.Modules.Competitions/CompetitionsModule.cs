using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ChangeCompetitionStatus;
using SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitionStatusChanges;
using SportsPlatform.Modules.Competitions.Features.Competitions.Logo;
using SportsPlatform.Modules.Competitions.Features.Competitions.UpdateCompetition;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions.AmendEditionRules;
using SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;
using SportsPlatform.Modules.Competitions.Features.Editions.CreateEdition;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEdition;
using SportsPlatform.Modules.Competitions.Features.Editions.GetEditionRules;
using SportsPlatform.Modules.Competitions.Features.Editions.UpdateEdition;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Entitlements;

namespace SportsPlatform.Modules.Competitions;

/// <summary>
/// Competitions: competitions, their editions with frozen rules, entrants, rosters, eligibility and structure
/// (docs/architecture/modules.md; S09). Every table is tenant-owned. S09-T1a: competitions (create, update, lifecycle,
/// logo, the directory, one competition and its history); S09-T1b: the <c>COMPETITION</c> scope chain; S09-T2b:
/// editions with draft rules and <c>MAX_ACTIVE_EDITIONS</c>; S09-T2c: the edition's lifecycle, frozen and amended rules
/// and their events.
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
        services.AddScoped<SetCompetitionLogoHandler>();
        services.AddScoped<RemoveCompetitionLogoHandler>();
        services.AddSingleton<IValidator<CreateCompetitionRequest>, CreateCompetitionRequestValidator>();
        services.AddSingleton<IValidator<UpdateCompetitionRequest>, UpdateCompetitionRequestValidator>();
        services.AddSingleton<IValidator<ChangeCompetitionStatusRequest>, ChangeCompetitionStatusRequestValidator>();
        services.AddSingleton<IValidator<ListCompetitionsRequest>, ListCompetitionsRequestValidator>();

        services.AddScoped<EditionRulesResolver>();
        services.AddQuotaUsage<EditionCount>(EditionCount.Code);
        services.AddScoped<CreateEditionHandler>();
        services.AddScoped<UpdateEditionHandler>();
        services.AddScoped<GetEditionHandler>();
        services.AddSingleton<IValidator<CreateEditionBody>, CreateEditionBodyValidator>();
        services.AddSingleton<IValidator<UpdateEditionBody>, UpdateEditionBodyValidator>();
        services.AddScoped<ChangeEditionStatusHandler>();
        services.AddScoped<AmendEditionRulesHandler>();
        services.AddScoped<GetEditionRulesHandler>();
        services.AddSingleton<IValidator<ChangeEditionRegistrationRequest>, ChangeEditionRegistrationRequestValidator>();
        services.AddSingleton<IValidator<CancelEditionRequest>, CancelEditionRequestValidator>();
        services.AddSingleton<IValidator<AmendEditionRulesBody>, AmendEditionRulesBodyValidator>();
        services.AddDomainEventSubscriber<EditionRulesVersionAdded, PublishEditionRulesEvents>();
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

        var editions = EditionsEndpoints.Group(competitions);
        CreateEditionEndpoint.Map(editions);
        GetEditionEndpoint.Map(editions);
        UpdateEditionEndpoint.Map(editions);
        ChangeEditionStatusEndpoints.Map(editions);
        GetEditionRulesEndpoint.Map(editions);
        AmendEditionRulesEndpoint.Map(editions);
    }
}
