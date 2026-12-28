using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using EngineStatus = SportsPlatform.Modules.SportsConfiguration.Contracts.Engines.ContestStatus;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>S11 D17: Match Operations and the engines each have a list of statuses, and the two can't drift apart.</summary>
public sealed class EngineStatusesTests
{
    [Fact]
    public void Both_lists_have_the_same_names() =>
        Enum.GetNames<ContestStatus>().ShouldBe(Enum.GetNames<EngineStatus>(), ignoreOrder: true);

    [Fact]
    public void Every_status_maps_to_the_engines_one_of_the_same_name() =>
        Enum.GetValues<ContestStatus>().ShouldAllBe(status => status.ToEngine().ToString() == status.ToString());

    [Fact]
    public void A_value_that_is_no_status_is_refused() =>
        Should.Throw<ArgumentOutOfRangeException>(() => ((ContestStatus)99).ToEngine());
}
