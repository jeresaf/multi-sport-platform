using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;

namespace SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

/// <summary>What a membership says beyond its team, person and dates (S08 D2, D7, D8): codes and numbers checked by the use case.</summary>
public sealed record PlayerMembershipDetails(string? Position, string? ShirtNumber, bool IsLoan);

/// <summary>How a membership ended (S08 D5): the last day as a member, the reason and an optional note (needed for <c>OTHER</c>).</summary>
public sealed record MembershipEnding(DateOnly EndDate, MembershipEndReason Reason, string? Note);

/// <summary>
/// A person playing for a team over a period of days (<c>teamops.player_memberships</c>, tenant-owned, S08 D2): its own
/// aggregate root. The team and the person are Registry's (IDs only, checked through its Contracts); the variant is the
/// team's, copied when created. A member on day D: <see cref="StartDate"/> ≤ D and (<see cref="EndDate"/> is null or
/// ≥ D). A membership is open (<see cref="IsOpen"/>) until it ends; an ended one keeps its row and history (AR-18).
/// </summary>
public sealed class PlayerMembership : AggregateRoot, ITenantOwned
{
    public const int VariantMaxLength = 50;
    public const int PositionMaxLength = 50;
    public const int EndNoteMaxLength = 500;

    private readonly List<PlayerMembershipStatusChange> _statusHistory = [];

    private PlayerMembership()
    {
    }

    private PlayerMembership(
        Guid teamId, Guid personId, string variant, DateOnly startDate, PlayerMembershipDetails details, MembershipSource source)
        : base(NewId())
    {
        if (teamId == Guid.Empty || personId == Guid.Empty)
        {
            throw new ArgumentException("A membership joins a team and a person.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(variant.Length, VariantMaxLength, nameof(variant));
        ArgumentNullException.ThrowIfNull(details);
        CheckDetails(details);
        TeamId = teamId;
        PersonId = personId;
        Variant = variant;
        StartDate = startDate;
        Position = details.Position;
        ShirtNumber = details.ShirtNumber;
        IsLoan = details.IsLoan;
        Source = source;
        Status = PlayerMembershipStatus.Active;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid TeamId { get; private set; }

    public Guid PersonId { get; private set; }

    /// <summary>The team's sport variant (a definition code); never changes.</summary>
    public string Variant { get; private set; } = string.Empty;

    /// <summary>The first day as a member, in the tenant's calendar.</summary>
    public DateOnly StartDate { get; private set; }

    /// <summary>The last day as a member; null while open.</summary>
    public DateOnly? EndDate { get; private set; }

    public PlayerMembershipStatus Status { get; private set; }

    public MembershipEndReason? EndReason { get; private set; }

    /// <summary>Free text kept with the membership: never personal data.</summary>
    public string? EndNote { get; private set; }

    /// <summary>A position code of the variant's definition.</summary>
    public string? Position { get; private set; }

    public string? ShirtNumber { get; private set; }

    public bool IsLoan { get; private set; }

    public MembershipSource Source { get; private set; }

    public bool IsOpen => EndDate is null;

    /// <summary>Ended as added in error (review #149 Q1): kept in the history, never a member, in no membership rule.</summary>
    public bool IsVoid => EndReason == MembershipEndReason.AddedInError;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<PlayerMembershipStatusChange> StatusHistory => _statusHistory;

    /// <summary>
    /// A new <c>ACTIVE</c> membership from <paramref name="startDate"/>, with the first row of its history. The use case
    /// has checked the team, the person and their athlete profile, the date, the position, the shirt number and the
    /// concurrency rule.
    /// </summary>
    public static PlayerMembership Start(
        Guid teamId,
        Guid personId,
        string variant,
        DateOnly startDate,
        PlayerMembershipDetails details,
        MembershipSource source,
        ICurrentActor actor,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var membership = new PlayerMembership(teamId, personId, variant, startDate, details, source);
        membership._statusHistory.Add(new PlayerMembershipStatusChange(membership.Id, null, PlayerMembershipStatus.Active, null, actor, now));
        membership.Changed(MembershipChange.Created);
        return membership;
    }

    /// <summary>
    /// A past membership (S08 D4), recorded whole: stored <c>ENDED</c> with its dates and reason, its history one row.
    /// The use case has checked that the dates are in order and not after today.
    /// </summary>
    public static PlayerMembership RecordPast(
        Guid teamId,
        Guid personId,
        string variant,
        DateOnly startDate,
        PlayerMembershipDetails details,
        MembershipEnding ending,
        MembershipSource source,
        ICurrentActor actor,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(actor);
        if (ending.EndDate < startDate)
        {
            throw new ArgumentException("A membership can't end before it starts.", nameof(ending));
        }

        var membership = new PlayerMembership(teamId, personId, variant, startDate, details, source);
        membership.Close(ending);
        membership._statusHistory.Add(new PlayerMembershipStatusChange(membership.Id, null, PlayerMembershipStatus.Ended, null, actor, now));
        membership.Changed(MembershipChange.Created);
        return membership;
    }

    /// <summary>
    /// Ends an open membership on <see cref="MembershipEnding.EndDate"/> (S08 D5): <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>
    /// when it has ended already, <c>PLAYER_MEMBERSHIP_DATES_INVALID</c> when the day is before its start.
    /// </summary>
    public Result End(MembershipEnding ending, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOpen)
        {
            return Result.Failure(TeamOperationsErrors.PlayerMembershipStatusInvalid);
        }

        if (ending.EndDate < StartDate)
        {
            return Result.Failure(TeamOperationsErrors.PlayerMembershipDatesInvalid);
        }

        var from = Status;
        Close(ending);
        _statusHistory.Add(new PlayerMembershipStatusChange(Id, from, PlayerMembershipStatus.Ended, null, actor, now));
        Changed(IsVoid ? MembershipChange.Voided : MembershipChange.Ended);
        return Result.Success();
    }

    /// <summary>
    /// Voids an ended membership that was recorded by mistake (review #149 R5, owner): its dates stay, its end reason
    /// becomes <c>ADDED_IN_ERROR</c>, a new note replaces the old one (which the history and audit keep), and an
    /// <c>ENDED → ENDED</c> row records it. An open or already void membership is <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>
    /// (an open one is ended with <see cref="End"/>).
    /// </summary>
    public Result Void(string? note, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (IsOpen || IsVoid)
        {
            return Result.Failure(TeamOperationsErrors.PlayerMembershipStatusInvalid);
        }

        if (note is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(note.Length, EndNoteMaxLength, nameof(note));
            EndNote = note;
        }

        EndReason = MembershipEndReason.AddedInError;
        _statusHistory.Add(new PlayerMembershipStatusChange(Id, Status, Status, note, actor, now));
        Changed(MembershipChange.Voided);
        return Result.Success();
    }

    /// <summary>
    /// <c>ACTIVE → SUSPENDED</c> with a reason (S08 D5): the member keeps the membership's days, its place in the
    /// concurrency rule and the shirt number. Any other status is <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>.
    /// </summary>
    public Result Suspend(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Move(PlayerMembershipStatus.Active, PlayerMembershipStatus.Suspended, reason, actor, now);
    }

    /// <summary><c>SUSPENDED → ACTIVE</c> with an optional reason (S08 D5); any other status is <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>.</summary>
    public Result Reinstate(string? reason, ICurrentActor actor, DateTimeOffset now) =>
        Move(PlayerMembershipStatus.Suspended, PlayerMembershipStatus.Active, reason, actor, now);

    /// <summary>
    /// Corrects an open membership's start date, position and shirt number (S08 D9), replacing all three; the names of
    /// the fields that changed. An ended membership is <c>PLAYER_MEMBERSHIP_STATUS_INVALID</c>: its dates and details
    /// stay as recorded. The use case has checked the date, the position, the number and the membership rules.
    /// </summary>
    public Result<IReadOnlyList<string>> Correct(DateOnly startDate, PlayerMembershipDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (!IsOpen)
        {
            return TeamOperationsErrors.PlayerMembershipStatusInvalid;
        }

        if (details.IsLoan != IsLoan)
        {
            throw new ArgumentException("A membership's loan flag never changes: end it and add another.", nameof(details));
        }

        CheckDetails(details);
        var changed = new List<string>();
        if (startDate != StartDate)
        {
            changed.Add("startDate");
        }

        if (!string.Equals(details.Position, Position, StringComparison.Ordinal))
        {
            changed.Add("position");
        }

        if (!string.Equals(details.ShirtNumber, ShirtNumber, StringComparison.Ordinal))
        {
            changed.Add("shirtNumber");
        }

        StartDate = startDate;
        Position = details.Position;
        ShirtNumber = details.ShirtNumber;
        if (changed.Count > 0)
        {
            Changed(MembershipChange.Updated);
        }

        return Result.Success<IReadOnlyList<string>>(changed);
    }

    /// <summary>Whether the membership covers any day from <paramref name="start"/> to <paramref name="end"/> (open-ended when null).</summary>
    public bool Overlaps(DateOnly start, DateOnly? end) =>
        (end is null || StartDate <= end) && (EndDate is null || EndDate >= start);

    private Result Move(
        PlayerMembershipStatus from, PlayerMembershipStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (Status != from)
        {
            return Result.Failure(TeamOperationsErrors.PlayerMembershipStatusInvalid);
        }

        Status = to;
        _statusHistory.Add(new PlayerMembershipStatusChange(Id, from, to, reason, actor, now));
        Changed(to == PlayerMembershipStatus.Suspended ? MembershipChange.Suspended : MembershipChange.Reinstated);
        return Result.Success();
    }

    /// <summary>Raises the change with the membership's state after it (S08 D16; published as <c>TeamMembershipChanged.V1</c>).</summary>
    private void Changed(MembershipChange change) =>
        Raise(new MembershipChangedDomainEvent(
            Id, MembershipKind.Player, TeamId, PersonId, Variant, MembershipStatuses.From(Status), StartDate, EndDate, change));

    private static void CheckDetails(PlayerMembershipDetails details)
    {
        if (details.Position is { } position)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(position);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(position.Length, PositionMaxLength, nameof(details));
        }

        if (details.ShirtNumber is not null && !ShirtNumbers.IsValid(details.ShirtNumber))
        {
            throw new ArgumentException("The shirt number is not valid.", nameof(details));
        }
    }

    private void Close(MembershipEnding ending)
    {
        if (ending.Reason == MembershipEndReason.Other && string.IsNullOrWhiteSpace(ending.Note))
        {
            throw new ArgumentException("An end for another reason needs a note.", nameof(ending));
        }

        if (ending.Note is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ending.Note);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(ending.Note.Length, EndNoteMaxLength, nameof(ending));
        }

        EndDate = ending.EndDate;
        EndReason = ending.Reason;
        EndNote = ending.Note;
        Status = PlayerMembershipStatus.Ended;
    }
}
