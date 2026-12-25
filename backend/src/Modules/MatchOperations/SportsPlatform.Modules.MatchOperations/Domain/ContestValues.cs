namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>Whether a contest came from the structure's pairings or was added by hand (S10 D2, D7).</summary>
public enum ContestSource
{
    Generated,
    Manual,
}

/// <summary>A fixture's publication (docs/domain/state-machines.md): a draft is private and may be deleted, a published one never.</summary>
public enum FixturePublication
{
    Draft,
    Published,
}

/// <summary>
/// A contest's status (docs/domain/state-machines.md, Contest status), never its sport phase or result. S11 and S12 add the
/// live ones.
/// </summary>
public enum ContestStatus
{
    NotStarted,
    Postponed,
    Cancelled,
}

/// <summary>Which side of a head-to-head contest a participant is.</summary>
public enum ContestSide
{
    Home,
    Away,
}

/// <summary>A participant: an entrant, or a slot for the winner or loser of an earlier pairing.</summary>
public enum ParticipantKind
{
    Entrant,
    WinnerOf,
    LoserOf,
}
