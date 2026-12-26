namespace SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

/// <summary>
/// A contest's status (docs/domain/state-machines.md, Contest status), never its sport phase or result. S11 and S12 add the
/// live ones. The engines keep their own (<c>Engines.ContestStatus</c> in Sports Configuration), with every live status.
/// </summary>
public enum ContestStatus
{
    NotStarted,
    Postponed,
    Cancelled,
}
