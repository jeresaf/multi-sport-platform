namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

/// <summary>
/// A typed parameter with its default: <see cref="Min"/> and <see cref="Max"/> for a number, <see cref="Values"/> for a
/// choice or a list (the codes a list may hold, in no particular order; empty otherwise). A <see cref="Nullable"/>
/// whole number or day may also be <see cref="ParameterValue.Null"/> (no limit, no day), and its default may be. The
/// validator has checked that the default fits.
/// </summary>
public sealed record ParameterDefinition(
    ParameterType Type,
    string Label,
    ParameterValue Default,
    string? Description = null,
    int? Min = null,
    int? Max = null)
{
    public IReadOnlyList<string> Values { get; init; } = [];

    /// <summary>Whether the value may be null; only a whole number or a day may be (S09 D12).</summary>
    public bool Nullable { get; init; }
}
