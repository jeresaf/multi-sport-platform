using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>
/// A person on a roster (<c>competition.roster_entries</c>, tenant-owned, S09 D9): picked from one of the team's player
/// memberships (<see cref="MembershipId"/>, Team Operations', no foreign key), with the roster's own shirt number
/// (RULE-ROS-004: it may differ from the membership's) and position. A removed entry stays (AR-18); adding the person
/// again makes a new entry. Changed only through its <see cref="Roster"/>.
/// </summary>
public sealed class RosterEntry : Entity, ITenantOwned
{
    public const int ShirtNumberMaxLength = 3;
    public const int PositionMaxLength = 50;
    public const int RemovalReasonMaxLength = 500;

    private RosterEntry()
    {
    }

    /// <summary>An active entry of <paramref name="rosterId"/>; the use cases add entries through <see cref="Roster.AddEntry"/>.</summary>
    public RosterEntry(Guid rosterId, Guid personId, Guid membershipId, string? shirtNumber, string? position, DateOnly addedOn)
        : base(NewId())
    {
        if (personId == Guid.Empty)
        {
            throw new ArgumentException("A roster entry is a person's.", nameof(personId));
        }

        if (membershipId == Guid.Empty)
        {
            throw new ArgumentException("A roster entry comes from a membership.", nameof(membershipId));
        }

        RosterId = rosterId;
        PersonId = personId;
        MembershipId = membershipId;
        AddedOn = addedOn;
        Status = RosterEntryStatus.Active;
        SetDetails(shirtNumber, position);
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid RosterId { get; private set; }

    /// <summary>A Registry person of the tenant (no foreign key across modules).</summary>
    public Guid PersonId { get; private set; }

    /// <summary>The Team Operations player membership the entry came from (no foreign key across modules).</summary>
    public Guid MembershipId { get; private set; }

    /// <summary>One to three digits as text, compared exactly (S08 D7); unique among the roster's active entries.</summary>
    public string? ShirtNumber { get; private set; }

    /// <summary>A position code of the sport definition the edition's rules pin.</summary>
    public string? Position { get; private set; }

    public RosterEntryStatus Status { get; private set; }

    /// <summary>The day in the tenant's calendar the person was added.</summary>
    public DateOnly AddedOn { get; private set; }

    /// <summary>The day in the tenant's calendar the entry was removed; null while active.</summary>
    public DateOnly? RemovedOn { get; private set; }

    /// <summary>Why it was removed; free text kept permanently, never personal data.</summary>
    public string? RemovalReason { get; private set; }

    public bool IsActive => Status == RosterEntryStatus.Active;

    internal void SetDetails(string? shirtNumber, string? position)
    {
        if (shirtNumber is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(shirtNumber);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(shirtNumber.Length, ShirtNumberMaxLength, nameof(shirtNumber));
        }

        if (position is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(position);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(position.Length, PositionMaxLength, nameof(position));
        }

        ShirtNumber = shirtNumber;
        Position = position;
    }

    internal void Remove(string reason, DateOnly removedOn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, RemovalReasonMaxLength, nameof(reason));
        Status = RosterEntryStatus.Removed;
        RemovedOn = removedOn;
        RemovalReason = reason;
    }
}
