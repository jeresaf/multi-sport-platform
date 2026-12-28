using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>Whether an official's assignment stands (docs/domain/state-machines.md, Official assignment).</summary>
public enum OfficialAssignmentStatus
{
    Assigned,
    Removed,
}

/// <summary>
/// A person assigned to officiate a contest (<c>operations.contest_officials</c>, tenant-owned, S11 D4): the role, a code of the
/// sport definition the contest's rules pin, and what the assignment was judged on, the grade and the licence's last day as
/// they were then (null when none was recorded). Never the licence number. A row is never deleted: a removal closes it for good,
/// and another role is another assignment. The person is Registry's, so there is no foreign key.
/// </summary>
public sealed class ContestOfficial : AggregateRoot, ITenantOwned
{
    public const int GradeMaxLength = 100;
    public const int RemovalReasonMaxLength = 500;

    private ContestOfficial()
    {
    }

    private ContestOfficial(Guid contestId, Guid personId, string role)
        : base(NewId())
    {
        ContestId = contestId;
        PersonId = personId;
        Role = role;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    public Guid PersonId { get; private set; }

    public string Role { get; private set; } = string.Empty;

    public OfficialAssignmentStatus Status { get; private set; }

    /// <summary>The grade held when assigned.</summary>
    public string? Grade { get; private set; }

    /// <summary>The licence's last day when assigned.</summary>
    public DateOnly? LicenceValidUntil { get; private set; }

    public ActorKind AssignedByKind { get; private set; }

    public Guid AssignedById { get; private set; }

    public DateTimeOffset AssignedAt { get; private set; }

    public ActorKind? RemovedByKind { get; private set; }

    public Guid? RemovedById { get; private set; }

    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>For the organisation only, and kept permanently: never personal data.</summary>
    public string? RemovalReason { get; private set; }

    /// <summary>
    /// <c>contest.official.assign</c>. The use case checks the contest, the role, the person and their other contests first.
    /// </summary>
    public static ContestOfficial Assign(
        Guid contestId, Guid personId, string role, string? grade, DateOnly? licenceValidUntil, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        if (contestId == Guid.Empty || personId == Guid.Empty)
        {
            throw new ArgumentException("An assignment is a person's at a contest.", nameof(personId));
        }

        return new ContestOfficial(contestId, personId, role)
        {
            Grade = grade,
            LicenceValidUntil = licenceValidUntil,
            AssignedByKind = actor.Kind,
            AssignedById = actor.ActorId,
            AssignedAt = now,
        };
    }

    /// <summary><c>ASSIGNED → REMOVED</c> (<c>contest.official.remove</c>). The use case refuses a removed one first.</summary>
    public void Remove(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status != OfficialAssignmentStatus.Assigned)
        {
            throw new InvalidOperationException("The assignment is already removed.");
        }

        Status = OfficialAssignmentStatus.Removed;
        RemovedByKind = actor.Kind;
        RemovedById = actor.ActorId;
        RemovedAt = now;
        RemovalReason = reason.Trim();
    }
}
