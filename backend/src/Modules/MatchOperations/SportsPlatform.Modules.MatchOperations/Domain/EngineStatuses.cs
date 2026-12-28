using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using EngineStatus = SportsPlatform.Modules.SportsConfiguration.Contracts.Engines.ContestStatus;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// The one mapping of a contest's status to the engines' own (S11 D17): Sports Configuration can't depend on this module.
/// </summary>
public static class EngineStatuses
{
    public static EngineStatus ToEngine(this ContestStatus status) => status switch
    {
        ContestStatus.NotStarted => EngineStatus.NotStarted,
        ContestStatus.Delayed => EngineStatus.Delayed,
        ContestStatus.Postponed => EngineStatus.Postponed,
        ContestStatus.Cancelled => EngineStatus.Cancelled,
        ContestStatus.Live => EngineStatus.Live,
        ContestStatus.Interrupted => EngineStatus.Interrupted,
        ContestStatus.Suspended => EngineStatus.Suspended,
        ContestStatus.Abandoned => EngineStatus.Abandoned,
        ContestStatus.Ended => EngineStatus.Ended,
        ContestStatus.Closed => EngineStatus.Closed,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
