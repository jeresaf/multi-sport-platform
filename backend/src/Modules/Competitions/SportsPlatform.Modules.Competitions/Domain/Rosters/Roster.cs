using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>
/// An entrant's roster (<c>competition.rosters</c>, S09 D9, ADR-0008): one per approved registration, created with the
/// approval as a <c>DRAFT</c>. It holds its entries and its status history; <see cref="EditionId"/> and
/// <see cref="TeamId"/> are the registration's, which never change. The use cases check what the roster can't see: the
/// candidates (the team's players on the roster's day), another roster of the edition holding the person, the position
/// codes and the edition's limits, which they pass in.
/// </summary>
public sealed class Roster : AggregateRoot, ITenantOwned
{
    public const int ReasonMaxLength = RosterStatusChange.ReasonMaxLength;

    private readonly List<RosterEntry> _entries = [];
    private readonly List<RosterStatusChange> _statusHistory = [];

    private Roster()
    {
    }

    private Roster(Guid registrationId, Guid editionId, Guid teamId)
        : base(NewId())
    {
        RegistrationId = registrationId;
        EditionId = editionId;
        TeamId = teamId;
        Status = RosterStatus.Draft;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid RegistrationId { get; private set; }

    public Guid EditionId { get; private set; }

    /// <summary>A Registry team of the tenant (no foreign key across modules): the registration's.</summary>
    public Guid TeamId { get; private set; }

    public RosterStatus Status { get; private set; }

    /// <summary>The edition's rules version the roster was last submitted against; null before then or before the freeze.</summary>
    public int? CheckedRulesVersion { get; private set; }

    public IReadOnlyList<RosterEntry> Entries => _entries;

    public IReadOnlyList<RosterStatusChange> StatusHistory => _statusHistory;

    public int ActiveEntryCount => _entries.Count(entry => entry.IsActive);

    /// <summary>
    /// The <c>DRAFT</c> roster of a registration that has just become an entrant (<see cref="RegistrationBecameEntrant"/>),
    /// with the first row of its history: the edition and the team are the registration's.
    /// </summary>
    public static Roster Create(Guid registrationId, Guid editionId, Guid teamId, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (registrationId == Guid.Empty || editionId == Guid.Empty || teamId == Guid.Empty)
        {
            throw new ArgumentException("A roster is a registration's, in its edition, of its team.");
        }

        var roster = new Roster(registrationId, editionId, teamId);
        roster._statusHistory.Add(new RosterStatusChange(roster.Id, null, RosterStatus.Draft, null, actor, now));
        return roster;
    }

    /// <summary>The active entry of <paramref name="personId"/>, if any.</summary>
    public RosterEntry? ActiveEntryOf(Guid personId) => _entries.FirstOrDefault(entry => entry.IsActive && entry.PersonId == personId);

    /// <summary>The active entry wearing <paramref name="shirtNumber"/> other than <paramref name="except"/>, if any.</summary>
    public RosterEntry? ActiveEntryWearing(string shirtNumber, Guid? except = null) =>
        _entries.FirstOrDefault(entry => entry.IsActive && entry.Id != except
            && string.Equals(entry.ShirtNumber, shirtNumber, StringComparison.Ordinal));

    /// <summary>
    /// Adds <paramref name="personId"/> from <paramref name="membershipId"/> (D10): only in <c>DRAFT</c> or <c>REOPENED</c>
    /// (<c>ROSTER_STATUS_INVALID</c>), not twice (<c>ROSTER_PERSON_ALREADY_ADDED</c>), within <paramref name="max"/>
    /// active entries (<c>ROSTER_FULL</c>) and with a number no other active entry wears (<c>ROSTER_SHIRT_NUMBER_TAKEN</c>).
    /// </summary>
    public Result<RosterEntry> AddEntry(
        Guid personId, Guid membershipId, string? shirtNumber, string? position, int max, DateOnly addedOn)
    {
        if (!RosterTransitions.TakesEntryChanges(Status))
        {
            return CompetitionsErrors.RosterStatusInvalid;
        }

        if (ActiveEntryOf(personId) is not null)
        {
            return CompetitionsErrors.RosterPersonAlreadyAdded;
        }

        if (ActiveEntryCount >= max)
        {
            return CompetitionsErrors.RosterFull;
        }

        if (shirtNumber is not null && ActiveEntryWearing(shirtNumber) is not null)
        {
            return CompetitionsErrors.RosterShirtNumberTaken;
        }

        var entry = new RosterEntry(Id, personId, membershipId, shirtNumber, position, addedOn);
        _entries.Add(entry);
        return Result.Success(entry);
    }

    /// <summary>
    /// Sets an active entry's number and position (both replaced; null clears), in <c>DRAFT</c> or <c>REOPENED</c>: an
    /// unknown entry is <c>ROSTER_ENTRY_NOT_FOUND</c>, a removed one <c>ROSTER_ENTRY_REMOVED</c>.
    /// </summary>
    public Result UpdateEntry(Guid entryId, string? shirtNumber, string? position)
    {
        var (entry, refusal) = ChangeableEntry(entryId);
        if (entry is null)
        {
            return Result.Failure(refusal!);
        }

        if (shirtNumber is not null && ActiveEntryWearing(shirtNumber, except: entry.Id) is not null)
        {
            return Result.Failure(CompetitionsErrors.RosterShirtNumberTaken);
        }

        entry.SetDetails(shirtNumber, position);
        return Result.Success();
    }

    /// <summary>Removes an active entry with a reason, in <c>DRAFT</c> or <c>REOPENED</c>; the entry stays (AR-18).</summary>
    public Result RemoveEntry(Guid entryId, string reason, DateOnly removedOn)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var (entry, refusal) = ChangeableEntry(entryId);
        if (entry is null)
        {
            return Result.Failure(refusal!);
        }

        entry.Remove(reason.Trim(), removedOn);
        return Result.Success();
    }

    /// <summary>
    /// <c>DRAFT | REOPENED → SUBMITTED</c>, on to <c>APPROVED</c> when <paramref name="requiresApproval"/> is false (two
    /// history rows). Fewer active entries than <paramref name="min"/> is <c>ROSTER_TOO_SMALL</c>, more than
    /// <paramref name="max"/> (an amendment lowered it) <c>ROSTER_TOO_LARGE</c>. Records the rules version checked against
    /// (null before the edition's rules are frozen).
    /// </summary>
    public Result Submit(int min, int max, bool requiresApproval, int? rulesVersion, ICurrentActor actor, DateTimeOffset now)
    {
        if (!RosterTransitions.IsAllowed(Status, RosterStatus.Submitted))
        {
            return Result.Failure(CompetitionsErrors.RosterStatusInvalid);
        }

        if (ActiveEntryCount < min)
        {
            return Result.Failure(CompetitionsErrors.RosterTooSmall);
        }

        if (ActiveEntryCount > max)
        {
            return Result.Failure(CompetitionsErrors.RosterTooLarge);
        }

        MoveTo(RosterStatus.Submitted, null, actor, now);
        CheckedRulesVersion = rulesVersion;
        if (!requiresApproval)
        {
            MoveTo(RosterStatus.Approved, null, actor, now);
        }

        return Result.Success();
    }

    /// <summary><c>SUBMITTED → APPROVED</c>.</summary>
    public Result Approve(ICurrentActor actor, DateTimeOffset now) => Move(RosterStatus.Approved, null, actor, now);

    /// <summary><c>SUBMITTED → DRAFT</c> with notes for the team.</summary>
    public Result Return(string notes, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(notes);
        return Move(RosterStatus.Draft, notes.Trim(), actor, now);
    }

    /// <summary><c>APPROVED → LOCKED</c>, raising <see cref="RosterBecameLocked"/> (<paramref name="edition"/> is the roster's).</summary>
    public Result Lock(Edition edition, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(edition);
        if (edition.Id != EditionId)
        {
            throw new ArgumentException("A roster is locked with its own edition.", nameof(edition));
        }

        var moved = Move(RosterStatus.Locked, null, actor, now);
        if (moved.IsSuccess)
        {
            Raise(new RosterBecameLocked(Id, RegistrationId, EditionId, edition.CompetitionId, TeamId, now));
        }

        return moved;
    }

    /// <summary><c>LOCKED → REOPENED</c> with a reason: entries change again until it is submitted.</summary>
    public Result Reopen(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Move(RosterStatus.Reopened, reason.Trim(), actor, now);
    }

    private (RosterEntry? Entry, Error? Refusal) ChangeableEntry(Guid entryId)
    {
        if (!RosterTransitions.TakesEntryChanges(Status))
        {
            return (null, CompetitionsErrors.RosterStatusInvalid);
        }

        var entry = _entries.FirstOrDefault(e => e.Id == entryId);
        if (entry is null)
        {
            return (null, CompetitionsErrors.RosterEntryNotFound);
        }

        return entry.IsActive ? (entry, null) : (null, CompetitionsErrors.RosterEntryRemoved);
    }

    private Result Move(RosterStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        if (!RosterTransitions.IsAllowed(Status, to))
        {
            return Result.Failure(CompetitionsErrors.RosterStatusInvalid);
        }

        MoveTo(to, reason, actor, now);
        return Result.Success();
    }

    private void MoveTo(RosterStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var from = Status;
        Status = to;
        _statusHistory.Add(new RosterStatusChange(Id, from, to, reason, actor, now));
    }
}
