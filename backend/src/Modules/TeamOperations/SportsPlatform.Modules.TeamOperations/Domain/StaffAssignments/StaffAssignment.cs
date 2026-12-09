using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

/// <summary>A staff assignment's stored states (docs/domain/state-machines.md, Team Operations; S08 D10, as players' Q62).</summary>
public enum StaffAssignmentStatus
{
    Active,
    Suspended,
    Ended,
}

/// <summary>How an assignment ended (S08 D10): the last day in the role, the reason and an optional note (needed for <c>OTHER</c>).</summary>
public sealed record StaffAssignmentEnding(DateOnly EndDate, MembershipEndReason Reason, string? Note);

/// <summary>
/// A person working for a team in a staff role over a period of days (<c>teamops.staff_assignments</c>, tenant-owned,
/// S08 D10): its own aggregate root. The team and the person are Registry's (IDs only); the variant is the team's, the
/// role a <c>staff_roles</c> code of its definition. The lifecycle, dates and end reasons are a player membership's (D4,
/// D5), without loans: <c>LOAN_RETURNED</c> is refused (owner, S08-T2 plan). An assignment ended as
/// <c>ADDED_IN_ERROR</c> is void (as Q68, Q70): kept, in no rule, no one's assignment on any day.
/// </summary>
public sealed class StaffAssignment : AggregateRoot, ITenantOwned
{
    public const int VariantMaxLength = 50;
    public const int RoleMaxLength = 50;
    public const int EndNoteMaxLength = 500;

    private readonly List<StaffAssignmentStatusChange> _statusHistory = [];

    private StaffAssignment()
    {
    }

    private StaffAssignment(Guid teamId, Guid personId, string variant, string role, DateOnly startDate, MembershipSource source)
        : base(NewId())
    {
        if (teamId == Guid.Empty || personId == Guid.Empty)
        {
            throw new ArgumentException("An assignment joins a team and a person.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(variant.Length, VariantMaxLength, nameof(variant));
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(role.Length, RoleMaxLength, nameof(role));
        TeamId = teamId;
        PersonId = personId;
        Variant = variant;
        Role = role;
        StartDate = startDate;
        Source = source;
        Status = StaffAssignmentStatus.Active;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid TeamId { get; private set; }

    public Guid PersonId { get; private set; }

    /// <summary>The team's sport variant (a definition code); never changes.</summary>
    public string Variant { get; private set; } = string.Empty;

    /// <summary>A <c>staff_roles</c> code of the variant's definition; never changes.</summary>
    public string Role { get; private set; } = string.Empty;

    /// <summary>The first day in the role, in the tenant's calendar.</summary>
    public DateOnly StartDate { get; private set; }

    /// <summary>The last day in the role; null while open.</summary>
    public DateOnly? EndDate { get; private set; }

    public StaffAssignmentStatus Status { get; private set; }

    public MembershipEndReason? EndReason { get; private set; }

    /// <summary>Free text kept with the assignment: never personal data.</summary>
    public string? EndNote { get; private set; }

    public MembershipSource Source { get; private set; }

    public bool IsOpen => EndDate is null;

    /// <summary>Ended as added in error: kept in the history, never anyone's assignment, in no rule.</summary>
    public bool IsVoid => EndReason == MembershipEndReason.AddedInError;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<StaffAssignmentStatusChange> StatusHistory => _statusHistory;

    /// <summary>Whether <paramref name="reason"/> can end an assignment: every membership end reason but <c>LOAN_RETURNED</c>.</summary>
    public static bool IsEndReason(MembershipEndReason reason) => reason != MembershipEndReason.LoanReturned;

    /// <summary>
    /// A new <c>ACTIVE</c> assignment from <paramref name="startDate"/>, with the first row of its history. The use case
    /// has checked the team, the person and their capability, the date, the role and the same-role rule.
    /// </summary>
    public static StaffAssignment Start(
        Guid teamId, Guid personId, string variant, string role, DateOnly startDate, MembershipSource source, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var assignment = new StaffAssignment(teamId, personId, variant, role, startDate, source);
        assignment._statusHistory.Add(new StaffAssignmentStatusChange(assignment.Id, null, StaffAssignmentStatus.Active, null, actor, now));
        assignment.Changed(MembershipChange.Created);
        return assignment;
    }

    /// <summary>A past assignment (S08 D10, as D4): stored <c>ENDED</c> with its dates and reason, its history one row.</summary>
    public static StaffAssignment RecordPast(
        Guid teamId,
        Guid personId,
        string variant,
        string role,
        DateOnly startDate,
        StaffAssignmentEnding ending,
        MembershipSource source,
        ICurrentActor actor,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(actor);
        if (ending.EndDate < startDate)
        {
            throw new ArgumentException("An assignment can't end before it starts.", nameof(ending));
        }

        if (ending.Reason == MembershipEndReason.AddedInError)
        {
            throw new ArgumentException("A past assignment isn't recorded as added in error.", nameof(ending));
        }

        var assignment = new StaffAssignment(teamId, personId, variant, role, startDate, source);
        assignment.Close(ending);
        assignment._statusHistory.Add(new StaffAssignmentStatusChange(assignment.Id, null, StaffAssignmentStatus.Ended, null, actor, now));
        assignment.Changed(MembershipChange.Created);
        return assignment;
    }

    /// <summary>
    /// Ends an open assignment on <see cref="StaffAssignmentEnding.EndDate"/>: <c>STAFF_ASSIGNMENT_STATUS_INVALID</c> when
    /// it has ended already, <c>STAFF_ASSIGNMENT_DATES_INVALID</c> when the day is before its start.
    /// </summary>
    public Result End(StaffAssignmentEnding ending, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsOpen)
        {
            return Result.Failure(TeamOperationsErrors.StaffAssignmentStatusInvalid);
        }

        if (ending.EndDate < StartDate)
        {
            return Result.Failure(TeamOperationsErrors.StaffAssignmentDatesInvalid);
        }

        var from = Status;
        Close(ending);
        _statusHistory.Add(new StaffAssignmentStatusChange(Id, from, StaffAssignmentStatus.Ended, null, actor, now));
        Changed(IsVoid ? MembershipChange.Voided : MembershipChange.Ended);
        return Result.Success();
    }

    /// <summary>
    /// Voids an ended assignment recorded by mistake (as Q70): its dates stay, its end reason becomes
    /// <c>ADDED_IN_ERROR</c>, a new note replaces the old one, and an <c>ENDED → ENDED</c> row records it. An open or
    /// already void assignment is <c>STAFF_ASSIGNMENT_STATUS_INVALID</c>.
    /// </summary>
    public Result Void(string? note, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (IsOpen || IsVoid)
        {
            return Result.Failure(TeamOperationsErrors.StaffAssignmentStatusInvalid);
        }

        if (note is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(note.Length, EndNoteMaxLength, nameof(note));
            EndNote = note;
        }

        EndReason = MembershipEndReason.AddedInError;
        _statusHistory.Add(new StaffAssignmentStatusChange(Id, Status, Status, note, actor, now));
        Changed(MembershipChange.Voided);
        return Result.Success();
    }

    /// <summary><c>ACTIVE → SUSPENDED</c> with a reason; any other status is <c>STAFF_ASSIGNMENT_STATUS_INVALID</c>.</summary>
    public Result Suspend(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Move(StaffAssignmentStatus.Active, StaffAssignmentStatus.Suspended, reason, actor, now);
    }

    /// <summary><c>SUSPENDED → ACTIVE</c> with an optional reason; any other status is <c>STAFF_ASSIGNMENT_STATUS_INVALID</c>.</summary>
    public Result Reinstate(string? reason, ICurrentActor actor, DateTimeOffset now) =>
        Move(StaffAssignmentStatus.Suspended, StaffAssignmentStatus.Active, reason, actor, now);

    /// <summary>Whether the assignment covers any day from <paramref name="start"/> to <paramref name="end"/> (open-ended when null).</summary>
    public bool Overlaps(DateOnly start, DateOnly? end) =>
        (end is null || StartDate <= end) && (EndDate is null || EndDate >= start);

    private Result Move(
        StaffAssignmentStatus from, StaffAssignmentStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (Status != from)
        {
            return Result.Failure(TeamOperationsErrors.StaffAssignmentStatusInvalid);
        }

        Status = to;
        _statusHistory.Add(new StaffAssignmentStatusChange(Id, from, to, reason, actor, now));
        Changed(to == StaffAssignmentStatus.Suspended ? MembershipChange.Suspended : MembershipChange.Reinstated);
        return Result.Success();
    }

    /// <summary>Raises the change with the assignment's state after it (S08 D16; published as <c>TeamMembershipChanged.V1</c>).</summary>
    private void Changed(MembershipChange change) =>
        Raise(new MembershipChangedDomainEvent(
            Id, MembershipKind.Staff, TeamId, PersonId, Variant, MembershipStatuses.From(Status), StartDate, EndDate, change));

    private void Close(StaffAssignmentEnding ending)
    {
        if (!IsEndReason(ending.Reason))
        {
            throw new ArgumentException("A staff assignment has no loan to return.", nameof(ending));
        }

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
        Status = StaffAssignmentStatus.Ended;
    }
}
