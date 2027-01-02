using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Modules;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.Competitions.Contracts.Editions;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests;
using SportsPlatform.Modules.MatchOperations.Features.Contests.GetContest;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.MatchOperations.Features.Contests.ListContests;
using SportsPlatform.Modules.MatchOperations.Features.Contests.MoveContest;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Officials;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.MatchOperations.Features.Contests.StartContest;
using SportsPlatform.Modules.MatchOperations.Features.FixturePolicies;
using SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.GetFixturePolicy;
using SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.UpdateFixturePolicy;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.DiscardFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GenerateFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GetFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtureRounds;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListVenueCandidates;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublishFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.RescheduleFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleRounds;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.TeamFixtures;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.MatchOperations.Seed.Demo;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>
/// Match Operations: individual contests, from fixture to official result (docs/architecture/modules.md; S10). Every table
/// is tenant-owned. S10-T1b1: contests and their participants, and generating draft fixtures from a published structure.
/// S10-T1b2: the fixtures' admin reads. S10-T2: schedules, extra fixtures and the tenant's fixture policy.
/// S10-T3a1: publishing with conflicts checked, and schedule versions. S10-T3a2: rescheduling. S10-T3b1: postponing,
/// cancelling and replacing. S10-T3b2: what a published fixture stops in Competitions, and a cancelled edition's fixtures.
/// S10-T5b: the public read. S10-T5c: the team's door. S10-T8a: the DEMO fixtures.
/// S11-T2b1: the CONTEST scope and a contest's own read. S11-T2b2: the match board's read. S11-T3a: officials. S11-T3b1: their search and what is confirmed. S11-T3b2: their flags.
/// S11-T4a1: lineups and their drafts. S11-T4a2: whom they can name, and what the rules ask of them.
/// S11-T4b1: submitting, approving and returning them. S11-T4b2: late changes and their history.
/// S11-T4c: the team's own door to its lineup. S11-T5a: readiness and its overrides. S11-T5b: the start.
/// </summary>
public sealed class MatchOperationsModule : IModule
{
    public const string SchemaName = "operations";

    public string Name => "Match Operations";

    public string Schema => SchemaName;

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MatchOperationsDbContext>(configuration, Schema);

        services.AddScoped<FixtureEditions>();
        services.AddScoped<FixtureSchedules>();
        services.AddScoped<GenerateFixturesHandler>();
        services.AddSingleton<IValidator<ScheduleFixtureRequest>, ScheduleFixtureRequestValidator>();
        services.AddScoped<ScheduleFixtureHandler>();
        services.AddSingleton<IValidator<ScheduleRoundsRequest>, ScheduleRoundsRequestValidator>();
        services.AddScoped<ScheduleRoundsHandler>();
        services.AddSingleton<IValidator<VenueCandidatesRequest>, VenueCandidatesRequestValidator>();
        services.AddScoped<ListVenueCandidatesHandler>();
        services.AddScoped<FixtureConflictFinder>();
        services.AddScoped<FixtureReader>();
        services.AddSingleton<IValidator<ListFixturesRequest>, ListFixturesRequestValidator>();
        services.AddScoped<ListFixturesHandler>();
        services.AddScoped<ListFixtureRoundsHandler>();
        services.AddScoped<GetFixtureHandler>();
        services.AddSingleton<IValidator<CreateFixtureRequest>, CreateFixtureRequestValidator>();
        services.AddScoped<CreateFixtureHandler>();
        services.AddScoped<DiscardFixtureHandler>();
        services.AddSingleton<IValidator<PublishFixturesRequest>, PublishFixturesRequestValidator>();
        services.AddScoped<PublishFixturesHandler>();
        services.AddSingleton<IValidator<RescheduleFixtureRequest>, RescheduleFixtureRequestValidator>();
        services.AddScoped<RescheduleFixtureHandler>();
        services.AddDomainEventSubscriber<ContestMoved, PublishContestRescheduled>();
        services.AddSingleton<IValidator<ChangeContestStatusRequest>, ChangeContestStatusRequestValidator>();
        services.AddScoped<ChangeContestStatusHandler>();
        services.AddDomainEventSubscriber<ContestStatusMoved, PublishContestStatusChanged>();
        services.AddScoped<IStructureUsage, StructureUsage>();
        services.AddIntegrationEventConsumer<EditionCancelled.V1, EditionCancelledConsumer, MatchOperationsDbContext>(
            EditionCancelledConsumer.Name);
        services.AddScoped<PublishedFixtureReader>();
        services.AddSingleton<IValidator<ListTeamFixturesRequest>, ListTeamFixturesRequestValidator>();
        services.AddScoped<ListTeamFixturesHandler>();
        services.AddSingleton<IValidator<ListPublicFixturesRequest>, ListPublicFixturesRequestValidator>();
        services.AddScoped<ListPublicFixturesHandler>();
        services.AddScoped<IScopeChainProvider, ContestScopeChain>();
        services.AddScoped<GetContestHandler>();
        services.AddSingleton<IValidator<ListContestsRequest>, ListContestsRequestValidator>();
        services.AddScoped<ListContestsHandler>();
        services.AddScoped<OfficialChanges>();
        services.AddScoped<OfficialChecks>();
        services.AddScoped<ListOfficialsHandler>();
        services.AddSingleton<IValidator<OfficialCandidatesRequest>, OfficialCandidatesRequestValidator>();
        services.AddScoped<ListOfficialCandidatesHandler>();
        services.AddSingleton<IValidator<AssignOfficialRequest>, AssignOfficialRequestValidator>();
        services.AddScoped<AssignOfficialHandler>();
        services.AddSingleton<IValidator<RemoveOfficialRequest>, RemoveOfficialRequestValidator>();
        services.AddScoped<RemoveOfficialHandler>();
        services.AddScoped<GetFixturePolicyHandler>();
        services.AddSingleton<IValidator<UpdateFixturePolicyRequest>, UpdateFixturePolicyRequestValidator>();
        services.AddScoped<UpdateFixturePolicyHandler>();
        services.AddScoped<LineupTeam>();
        services.AddScoped<LineupChanges>();
        services.AddScoped<GetLineupHandler>();
        services.AddScoped<ListLineupCandidatesHandler>();
        services.AddSingleton<IValidator<SaveLineupRequest>, SaveLineupRequestValidator>();
        services.AddScoped<SaveLineupHandler>();
        services.AddSingleton<IValidator<SubmitLineupRequest>, SubmitLineupRequestValidator>();
        services.AddSingleton<IValidator<ApproveLineupRequest>, ApproveLineupRequestValidator>();
        services.AddSingleton<IValidator<ReturnLineupRequest>, ReturnLineupRequestValidator>();
        services.AddSingleton<IValidator<LateLineupChangeRequest>, LateLineupChangeRequestValidator>();
        services.AddScoped<MoveLineupHandler>();
        services.AddScoped<ListLineupHistoryHandler>();
        services.AddScoped<TeamLineupHandler>();
        services.AddScoped<ContestReadiness>();
        services.AddSingleton<IValidator<OverrideReadinessRequest>, OverrideReadinessRequestValidator>();
        services.AddScoped<OverrideReadinessHandler>();
        services.AddScoped<StartContestHandler>();
        services.AddScoped<MoveContestHandler>();
        services.AddSeeder<DemoFixtureSeeder>();
    }

    public void MapEndpoints(ApiEndpointGroups groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var fixtures = FixturesEndpoints.Group(groups.Admin);
        ListFixturesEndpoint.Map(fixtures);
        ListFixtureRoundsEndpoint.Map(fixtures);
        GetFixtureEndpoint.Map(fixtures);
        ListVenueCandidatesEndpoint.Map(fixtures);
        GenerateFixturesEndpoint.Map(fixtures);
        ScheduleFixtureEndpoint.Map(fixtures);
        ScheduleRoundsEndpoint.Map(fixtures);
        CreateFixtureEndpoint.Map(fixtures);
        DiscardFixtureEndpoint.Map(fixtures);
        PublishFixturesEndpoint.Map(fixtures);
        RescheduleFixtureEndpoint.Map(fixtures);
        ChangeContestStatusEndpoints.Map(fixtures);

        ListTeamFixturesEndpoint.Map(groups.Admin);
        TeamLineupEndpoints.Map(groups.Admin);

        var contest = ContestsEndpoints.Group(groups.Admin);
        GetContestEndpoint.Map(contest);
        ListOfficialsEndpoint.Map(contest);
        ListOfficialCandidatesEndpoint.Map(contest);
        AssignOfficialEndpoint.Map(contest);
        RemoveOfficialEndpoint.Map(contest);
        GetLineupEndpoint.Map(contest);
        ListLineupCandidatesEndpoint.Map(contest);
        SaveLineupEndpoint.Map(contest);
        MoveLineupEndpoints.Map(contest);
        ListLineupHistoryEndpoint.Map(contest);
        OverrideReadinessEndpoint.Map(contest);
        StartContestEndpoint.Map(contest);
        MoveContestEndpoints.Map(contest);
        ListContestsEndpoints.Map(groups.Admin);

        var policies = FixturePoliciesEndpoints.Group(groups.Admin);
        GetFixturePolicyEndpoint.Map(policies);
        UpdateFixturePolicyEndpoint.Map(policies);

        PublicFixtureEndpoints.Map(groups.Public);
    }
}
