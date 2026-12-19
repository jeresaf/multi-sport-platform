using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;

namespace SportsPlatform.Modules.Competitions.Domain.Registrations;

/// <summary>
/// A team's registration for an edition (<c>competition.registrations</c>, S09 D8): entered directly by the competition
/// (created <c>APPROVED</c>) or applied for by the team (created <c>DRAFT</c>, then submitted and decided). An approved
/// registration is an <b>entrant</b>. The team lives in Registry: the use cases check it through its Contracts, so
/// <see cref="TeamId"/> has no foreign key. Every status change writes a history row; becoming an entrant raises
/// <see cref="RegistrationBecameEntrant"/>, and an entrant withdrawn or disqualified raises
/// <see cref="RegistrationEntrantRemoved"/>. The edition's status is checked here too
/// (<see cref="RegistrationTransitions"/>): <c>EDITION_STATUS_INVALID</c> when it doesn't allow the change.
/// </summary>
public sealed class Registration : AggregateRoot, ITenantOwned
{
    public const int NoteMaxLength = 500;
    public const int ReasonMaxLength = RegistrationStatusChange.ReasonMaxLength;

    private readonly List<RegistrationStatusChange> _statusHistory = [];

    private Registration()
    {
    }

    private Registration(Guid editionId, Guid teamId, RegistrationSource source, RegistrationStatus status, string? note)
        : base(NewId())
    {
        if (editionId == Guid.Empty)
        {
            throw new ArgumentException("A registration belongs to an edition.", nameof(editionId));
        }

        if (teamId == Guid.Empty)
        {
            throw new ArgumentException("A registration is a team's.", nameof(teamId));
        }

        if (note is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(note);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(note.Length, NoteMaxLength, nameof(note));
        }

        EditionId = editionId;
        TeamId = teamId;
        Source = source;
        Status = status;
        Note = note;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid EditionId { get; private set; }

    /// <summary>A Registry team of the tenant (no foreign key across modules).</summary>
    public Guid TeamId { get; private set; }

    public RegistrationStatus Status { get; private set; }

    public RegistrationSource Source { get; private set; }

    /// <summary>When the team submitted its application; null for a direct entry and a draft.</summary>
    public DateTimeOffset? SubmittedAt { get; private set; }

    /// <summary>When the last decision was taken (approve, reject, waitlist, direct entry, disqualify).</summary>
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>Why it was rejected or disqualified; free text kept permanently, never personal data.</summary>
    public string? DecisionReason { get; private set; }

    /// <summary>A note given with the entry or the application (at most 500 characters).</summary>
    public string? Note { get; private set; }

    public IReadOnlyList<RegistrationStatusChange> StatusHistory => _statusHistory;

    /// <summary>
    /// A direct entry (D8): an <c>APPROVED</c> registration of <paramref name="teamId"/>, an entrant at once. The use case
    /// has checked the team, that it has no other registration holding a place, and the entrant limit.
    /// </summary>
    public static Result<Registration> Enter(Edition edition, Guid teamId, string? note, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(actor);
        if (!RegistrationTransitions.TakesDirectEntry(edition.Status))
        {
            return CompetitionsErrors.EditionStatusInvalid;
        }

        var registration = new Registration(edition.Id, teamId, RegistrationSource.Direct, RegistrationStatus.Approved, note)
        {
            DecidedAt = now,
        };
        registration._statusHistory.Add(new RegistrationStatusChange(registration.Id, null, RegistrationStatus.Approved, null, actor, now));
        registration.Raise(new RegistrationBecameEntrant(registration.Id, edition.Id, edition.CompetitionId, teamId, now));
        return Result.Success(registration);
    }

    /// <summary>
    /// A team's application (D8): a <c>DRAFT</c> registration the team submits later. The team's routes (S09-T3b) check
    /// that registration is open.
    /// </summary>
    public static Registration Apply(Guid editionId, Guid teamId, string? note, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var registration = new Registration(editionId, teamId, RegistrationSource.Applied, RegistrationStatus.Draft, note);
        registration._statusHistory.Add(new RegistrationStatusChange(registration.Id, null, RegistrationStatus.Draft, null, actor, now));
        return registration;
    }

    /// <summary><c>DRAFT → SUBMITTED</c>.</summary>
    public Result Submit(ICurrentActor actor, DateTimeOffset now)
    {
        var moved = MoveTo(RegistrationStatus.Submitted, null, actor, now);
        if (moved.IsSuccess)
        {
            SubmittedAt = now;
        }

        return moved;
    }

    /// <summary>
    /// <c>SUBMITTED | WAITLISTED → APPROVED</c>, while the edition takes decisions. The use case has checked the entrant
    /// limit and the team.
    /// </summary>
    public Result Approve(Edition edition, ICurrentActor actor, DateTimeOffset now)
    {
        var editionStatus = StatusOf(edition);
        if (!RegistrationTransitions.TakesDecisions(editionStatus))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var moved = MoveTo(RegistrationStatus.Approved, null, actor, now);
        if (moved.IsSuccess)
        {
            DecidedAt = now;
            DecisionReason = null;
            Raise(new RegistrationBecameEntrant(Id, EditionId, edition.CompetitionId, TeamId, now));
        }

        return moved;
    }

    /// <summary><c>SUBMITTED → REJECTED</c> with a reason, while the edition takes decisions.</summary>
    public Result Reject(Edition edition, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        var editionStatus = StatusOf(edition);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!RegistrationTransitions.TakesDecisions(editionStatus))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var moved = MoveTo(RegistrationStatus.Rejected, reason.Trim(), actor, now);
        if (moved.IsSuccess)
        {
            DecidedAt = now;
            DecisionReason = reason.Trim();
        }

        return moved;
    }

    /// <summary><c>SUBMITTED → WAITLISTED</c>, while the edition takes decisions.</summary>
    public Result Waitlist(Edition edition, ICurrentActor actor, DateTimeOffset now)
    {
        var editionStatus = StatusOf(edition);
        if (!RegistrationTransitions.TakesDecisions(editionStatus))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var moved = MoveTo(RegistrationStatus.Waitlisted, null, actor, now);
        if (moved.IsSuccess)
        {
            DecidedAt = now;
        }

        return moved;
    }

    /// <summary>
    /// <c>DRAFT | SUBMITTED | APPROVED | WAITLISTED → WITHDRAWN</c> (Q76), while the edition isn't cancelled. An entrant
    /// withdrawn raises <see cref="RegistrationEntrantRemoved"/>.
    /// </summary>
    public Result Withdraw(Edition edition, ICurrentActor actor, DateTimeOffset now)
    {
        var editionStatus = StatusOf(edition);
        if (!RegistrationTransitions.TakesRemovals(editionStatus))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var wasEntrant = Status == RegistrationStatus.Approved;
        var moved = MoveTo(RegistrationStatus.Withdrawn, null, actor, now);
        if (moved.IsSuccess && wasEntrant)
        {
            Raise(new RegistrationEntrantRemoved(Id, EditionId, edition.CompetitionId, TeamId, RegistrationStatus.Withdrawn, now));
        }

        return moved;
    }

    /// <summary><c>APPROVED → DISQUALIFIED</c> with a reason, while the edition isn't cancelled.</summary>
    public Result Disqualify(Edition edition, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        var editionStatus = StatusOf(edition);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!RegistrationTransitions.TakesRemovals(editionStatus))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var moved = MoveTo(RegistrationStatus.Disqualified, reason.Trim(), actor, now);
        if (moved.IsSuccess)
        {
            DecidedAt = now;
            DecisionReason = reason.Trim();
            Raise(new RegistrationEntrantRemoved(Id, EditionId, edition.CompetitionId, TeamId, RegistrationStatus.Disqualified, now));
        }

        return moved;
    }

    /// <summary>The status of this registration's edition; another edition is a bug in the use case.</summary>
    private EditionStatus StatusOf(Edition edition)
    {
        ArgumentNullException.ThrowIfNull(edition);
        return edition.Id == EditionId
            ? edition.Status
            : throw new ArgumentException("The edition is not this registration's.", nameof(edition));
    }

    private Result MoveTo(RegistrationStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!RegistrationTransitions.IsAllowed(Status, to))
        {
            return Result.Failure(CompetitionsErrors.RegistrationStatusInvalid);
        }

        var from = Status;
        Status = to;
        _statusHistory.Add(new RegistrationStatusChange(Id, from, to, reason, actor, now));
        return Result.Success();
    }
}
