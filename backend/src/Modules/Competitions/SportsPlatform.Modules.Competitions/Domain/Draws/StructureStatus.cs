using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Domain.Draws;

/// <summary>
/// An edition's structure (S09 D13, docs/domain/state-machines.md "Stage structure"): <c>NONE → DRAFT</c> when a draw
/// runs, <c>DRAFT → PUBLISHED</c> and <c>PUBLISHED → DRAFT</c> (reopen) with S09-T5b.
/// </summary>
public enum StructureStatus
{
    None,
    Draft,
    Published,
}

/// <summary>Why an unpublished draw no longer matches its edition (S09 D13).</summary>
public enum StaleReason
{
    /// <summary>The approved entrants aren't the ones drawn.</summary>
    EntrantsChanged,

    /// <summary>The rules' template, format or format parameters aren't the ones the draw read.</summary>
    RulesChanged,
}

/// <summary>
/// Whether a draft structure's draw still matches its edition (S09 D13, owner, S09-T5a plan: worked out when read or
/// published, never stored). A published structure is never stale: a change after publishing changes nothing.
/// </summary>
public static class DrawStaleness
{
    /// <summary>
    /// The reasons <paramref name="draw"/> is stale against the edition's approved <paramref name="entrants"/> and its
    /// current <paramref name="rules"/>; none when it matches or <paramref name="status"/> isn't <c>DRAFT</c>. Only the
    /// set of entrants counts, not their order, and only the template, the format and its parameters: an override of a
    /// lineup or roster value doesn't touch the structure.
    /// </summary>
    public static IReadOnlyList<StaleReason> Of(
        StructureStatus status, Draw draw, IReadOnlyCollection<Guid> entrants, RulesSnapshot rules)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(entrants);
        ArgumentNullException.ThrowIfNull(rules);
        if (status != StructureStatus.Draft)
        {
            return [];
        }

        var reasons = new List<StaleReason>();
        var drawn = draw.Entrants.OfType<Guid>().ToHashSet();
        if (!drawn.SetEquals(entrants))
        {
            reasons.Add(StaleReason.EntrantsChanged);
        }

        if (draw.RulesTemplateCode != rules.Template.Code || draw.RulesTemplateVersion != rules.Template.Version
            || draw.FormatCode != rules.Format.Code || draw.FormatVersion != rules.Format.Version
            || !SameValues(draw.RulesParameters, rules.Format.Parameters))
        {
            reasons.Add(StaleReason.RulesChanged);
        }

        return reasons;
    }

    private static bool SameValues(IReadOnlyDictionary<string, ParameterValue> a, IReadOnlyDictionary<string, ParameterValue> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) && value.Equals(pair.Value));
}
