using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.IntegrationTests.Infrastructure;

namespace SportsPlatform.IntegrationTests.Authorization;

/// <summary>
/// The scope chain registry (S03-T5): a resource's chain is the resource and the scopes its module's provider puts above
/// it (a contest → its competition; the tenant is reached by tenant-wide assignments); one provider per resource type.
/// </summary>
public sealed class ScopeChainsTests
{
    private static readonly Guid _metroFootballLeague = new("0192a1b2-0000-7000-8000-00000000c001");
    private static readonly Guid _metroFootballLeagueOpener = new("0192a1b2-0000-7000-8000-00000000d001");
    private static readonly Guid _ntindaSwifts = new("0192a1b2-0000-7000-8000-00000000e001");

    private static readonly ScopeRef _competition = new(AssignmentScope.Competition, _metroFootballLeague);
    private static readonly ScopeRef _contest = new(AssignmentScope.Contest, _metroFootballLeagueOpener);

    [Fact]
    public async Task A_contests_chain_is_the_contest_and_the_scopes_above_it()
    {
        var chains = new ScopeChains([new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener, _competition)]);

        (await chains.ChainAsync(_contest, TestContext.Current.CancellationToken)).ShouldBe([_contest, _competition], ignoreOrder: true);
    }

    [Fact]
    public async Task A_resource_without_a_provider_or_unknown_to_it_is_its_own_chain()
    {
        var chains = new ScopeChains([new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener, _competition)]);
        var team = new ScopeRef(AssignmentScope.Team, _ntindaSwifts);
        var otherContest = new ScopeRef(AssignmentScope.Contest, _ntindaSwifts);

        (await chains.ChainAsync(team, TestContext.Current.CancellationToken)).ShouldBe([team]);
        (await chains.ChainAsync(otherContest, TestContext.Current.CancellationToken)).ShouldBe([otherContest]);
    }

    [Fact]
    public async Task A_resource_exists_when_its_types_provider_knows_it_and_a_type_without_a_provider_has_none()
    {
        var chains = new ScopeChains([new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener, _competition)]);

        (await chains.ExistsAsync(_contest, TestContext.Current.CancellationToken)).ShouldBeTrue();
        (await chains.ExistsAsync(new ScopeRef(AssignmentScope.Contest, _ntindaSwifts), TestContext.Current.CancellationToken)).ShouldBeFalse();
        (await chains.ExistsAsync(_competition, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task Resources_are_named_by_their_types_provider_and_unknown_ones_or_types_without_a_provider_are_left_out()
    {
        var team = new ScopeRef(AssignmentScope.Team, _ntindaSwifts);
        var chains = new ScopeChains(
        [
            new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener) { Name = "Metro Football League opener" },
            new FakeScopeChain(AssignmentScope.Team, _ntindaSwifts) { Name = "Ntinda Swifts FC Senior Men" },
        ]);

        var names = await chains.NamesAsync(
            [_contest, team, team, new ScopeRef(AssignmentScope.Contest, _ntindaSwifts), _competition], TestContext.Current.CancellationToken);

        names.ShouldBe(
            new Dictionary<ScopeRef, string> { [_contest] = "Metro Football League opener", [team] = "Ntinda Swifts FC Senior Men" },
            ignoreOrder: true);
    }

    [Fact]
    public void Two_providers_for_one_resource_type_stop_the_Host_at_startup()
    {
        using var app = new HostOnlyApp().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IScopeChainProvider>(_ => new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener, _competition));
            services.AddScoped<IScopeChainProvider>(_ => new FakeScopeChain(AssignmentScope.Contest, _metroFootballLeagueOpener));
            services.AddScoped<IScopeChainProvider>(_ => new FakeScopeChain(AssignmentScope.Competition, _metroFootballLeague));
        }));

        var exception = Should.Throw<InvalidOperationException>(() => app.Services);

        exception.Message.ShouldBe(
            "Each resource type has at most one scope chain provider:\nResource type CONTEST has 2 scope chain providers: FakeScopeChain, FakeScopeChain.");
    }
}
