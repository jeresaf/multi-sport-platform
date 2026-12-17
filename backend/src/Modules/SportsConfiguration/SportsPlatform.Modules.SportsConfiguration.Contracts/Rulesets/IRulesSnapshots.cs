namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

/// <summary>
/// Reads a stored effective-rules snapshot (S09 D16): the <see cref="RulesSnapshot.CanonicalJson"/> an edition froze,
/// back into the typed snapshot, so Competitions and Contest Operations never parse the rules themselves (AR-14). Pure:
/// it reads no template, format or definition, so a snapshot reads the same after newer versions are published.
/// </summary>
public interface IRulesSnapshots
{
    /// <summary>
    /// The snapshot in <paramref name="canonicalJson"/>, with its canonical text and hash worked out again from it (the
    /// same JSON in another key order or spacing, as <c>jsonb</c> gives it back, reads the same). A text that isn't a
    /// snapshot the resolver wrote throws: a stored snapshot is never invalid.
    /// </summary>
    RulesSnapshot Read(string canonicalJson);
}
