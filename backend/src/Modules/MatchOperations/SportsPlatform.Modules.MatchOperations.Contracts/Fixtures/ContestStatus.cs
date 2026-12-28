namespace SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

/// <summary>
/// A contest's status (docs/domain/state-machines.md, Contest status), never its sport phase or result. The engines
/// keep their own with the same names (<c>Engines.ContestStatus</c> in Sports Configuration, S11 D17).
/// </summary>
public enum ContestStatus
{
    NotStarted,
    Delayed,
    Postponed,
    Cancelled,
    Live,
    Interrupted,
    Suspended,
    Abandoned,
    Ended,
    Closed,
}
