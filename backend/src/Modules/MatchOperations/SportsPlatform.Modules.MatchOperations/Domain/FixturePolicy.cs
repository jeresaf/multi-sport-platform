using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>What happens to a fixture that clashes with another (S10 D11): refused, or allowed once the clash is confirmed.</summary>
public enum ConflictHandling
{
    Refuse,
    Warn,
}

/// <summary>
/// How a tenant's fixtures may clash (S10 D11, Q83): two contests of one team less than <see cref="EntrantGapMinutes"/>
/// apart, and two at one venue less than <see cref="VenueBufferMinutes"/> apart.
/// </summary>
public sealed record FixtureRules(ConflictHandling EntrantConflict, int EntrantGapMinutes, ConflictHandling VenueConflict, int VenueBufferMinutes)
{
    /// <summary>A week.</summary>
    public const int EntrantGapMaxMinutes = 10_080;

    public const int VenueBufferMaxMinutes = 240;

    /// <summary>A tenant's rules until its first change. Many grounds have more than one pitch, so a shared venue only warns.</summary>
    public static FixtureRules Default { get; } = new(ConflictHandling.Refuse, 0, ConflictHandling.Warn, 15);
}

/// <summary>
/// The tenant's fixture rules (<c>operations.fixture_policies</c>, S10 D11): one row per tenant, its own aggregate root. A
/// tenant without a row has <see cref="FixtureRules.Default"/>; the first change creates the row.
/// </summary>
public sealed class FixturePolicy : AggregateRoot, ITenantOwned
{
    private FixturePolicy()
    {
    }

    private FixturePolicy(FixtureRules rules)
        : base(NewId()) => Set(rules);

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public ConflictHandling EntrantConflict { get; private set; }

    public int EntrantGapMinutes { get; private set; }

    public ConflictHandling VenueConflict { get; private set; }

    public int VenueBufferMinutes { get; private set; }

    /// <summary>The tenant's first change of the defaults.</summary>
    public static FixturePolicy Create(FixtureRules rules) => new(Valid(rules));

    public FixtureRules ToRules() => new(EntrantConflict, EntrantGapMinutes, VenueConflict, VenueBufferMinutes);

    /// <summary>Replaces every rule; whether anything changed.</summary>
    public bool Change(FixtureRules rules)
    {
        if (Valid(rules) == ToRules())
        {
            return false;
        }

        Set(rules);
        return true;
    }

    private static FixtureRules Valid(FixtureRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(rules.EntrantGapMinutes, nameof(rules));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rules.EntrantGapMinutes, FixtureRules.EntrantGapMaxMinutes, nameof(rules));
        ArgumentOutOfRangeException.ThrowIfNegative(rules.VenueBufferMinutes, nameof(rules));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rules.VenueBufferMinutes, FixtureRules.VenueBufferMaxMinutes, nameof(rules));
        return rules;
    }

    private void Set(FixtureRules rules)
    {
        EntrantConflict = rules.EntrantConflict;
        EntrantGapMinutes = rules.EntrantGapMinutes;
        VenueConflict = rules.VenueConflict;
        VenueBufferMinutes = rules.VenueBufferMinutes;
    }
}
