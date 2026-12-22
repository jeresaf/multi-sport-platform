namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>What an edition lacks to start (S09 D4): named in <c>EDITION_NOT_READY</c>'s <c>missing</c>.</summary>
public enum StartRequirement
{
    /// <summary>At least two approved entrants.</summary>
    Entrants,

    /// <summary>A published structure.</summary>
    Structure,
}
