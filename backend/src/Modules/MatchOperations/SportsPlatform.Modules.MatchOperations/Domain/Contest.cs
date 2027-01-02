using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// A contest (<c>operations.contests</c>, tenant-owned, S10 D2): a fixture and, from S11, its live state. The structure's IDs
/// and codes are copied from the published draw, whose rows never change; they point outside the module, so they have no
/// foreign key. It starts as a <c>DRAFT</c> without a schedule.
/// </summary>
public sealed class Contest : AggregateRoot, ITenantOwned
{
    public const int CodeMaxLength = 50;
    public const int TimeZoneMaxLength = 64;

    private readonly List<ContestParticipant> _participants = [];
    private readonly List<ContestScheduleVersion> _scheduleVersions = [];
    private readonly List<ContestStatusChange> _statusChanges = [];

    private Contest()
    {
    }

    private Contest(Guid competitionId, Guid editionId, string variant, Guid drawId, ContestSource source, PlannedContest planned)
        : base(NewId())
    {
        CompetitionId = competitionId;
        EditionId = editionId;
        Variant = variant;
        Shape = ContestShape.HeadToHead;
        Source = source;
        DrawId = drawId;
        StageId = planned.StageId;
        StagePosition = planned.StagePosition;
        StageCode = planned.StageCode;
        RoundId = planned.RoundId;
        RoundNumber = planned.RoundNumber;
        RoundCode = planned.RoundCode;
        PairingId = planned.PairingId;
        PairingCode = planned.PairingCode;
        Sequence = planned.Sequence;
        _participants.Add(new ContestParticipant(Id, ContestSide.Home, planned.Home));
        _participants.Add(new ContestParticipant(Id, ContestSide.Away, planned.Away));
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid CompetitionId { get; private set; }

    public Guid EditionId { get; private set; }

    public string Variant { get; private set; } = string.Empty;

    public ContestShape Shape { get; private set; }

    public ContestSource Source { get; private set; }

    /// <summary>The draw whose structure the contest belongs to.</summary>
    public Guid DrawId { get; private set; }

    public Guid StageId { get; private set; }

    /// <summary>The stage's place in the structure, from 1: orders an edition's contests across its stages.</summary>
    public int StagePosition { get; private set; }

    public string StageCode { get; private set; } = string.Empty;

    public Guid RoundId { get; private set; }

    public int RoundNumber { get; private set; }

    public string RoundCode { get; private set; } = string.Empty;

    /// <summary>The pairing it plays; null for an extra contest added by hand (D7).</summary>
    public Guid? PairingId { get; private set; }

    public string? PairingCode { get; private set; }

    /// <summary>Its order in the round, from 1: the pairing's place, byes counted; an extra contest comes last.</summary>
    public int Sequence { get; private set; }

    public FixturePublication Publication { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public ContestStatus Status { get; private set; }

    /// <summary>The planned start; null until scheduled (D8), and again once postponed: the versions keep the last one (D14).</summary>
    public DateTimeOffset? StartsAt { get; private set; }

    /// <summary>The IANA time zone the schedule is local to.</summary>
    public string? TimeZone { get; private set; }

    /// <summary>The start's day in <see cref="TimeZone"/>.</summary>
    public DateOnly? LocalDate { get; private set; }

    /// <summary>When it should be over (D9), for planning only.</summary>
    public DateTimeOffset? PlannedEndAt { get; private set; }

    public Guid? VenueId { get; private set; }

    /// <summary>The current schedule version; null while <c>DRAFT</c> (ADR-0007).</summary>
    public int? ScheduleVersion { get; private set; }

    /// <summary>When it was started, by the server's clock (S11 D12); null until then.</summary>
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>When it was ended; null until then, and for one that was abandoned.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>The version of the edition's rules it is played under, fixed at its start.</summary>
    public int? RulesVersion { get; private set; }

    /// <summary>How much of it is recorded (sport-engine.md §1), fixed at its start.</summary>
    public CoverageLevel? Coverage { get; private set; }

    /// <summary>The home side, then the away side.</summary>
    public IReadOnlyList<ContestParticipant> Participants => _participants;

    /// <summary>The versions added through this instance, and the stored ones when a use case loaded them.</summary>
    public IReadOnlyList<ContestScheduleVersion> ScheduleVersions => _scheduleVersions;

    /// <summary>The status changes made through this instance (the stored ones are read by query, not loaded).</summary>
    public IReadOnlyList<ContestStatusChange> StatusChanges => _statusChanges;

    /// <summary>A draft for a pairing of the edition's published structure (<c>fixture.generate</c>, D4).</summary>
    public static Contest Generate(Guid competitionId, Guid editionId, string variant, Guid drawId, PlannedContest planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        if (planned.PairingId is null)
        {
            throw new ArgumentException("A generated contest plays a pairing.", nameof(planned));
        }

        return Create(competitionId, editionId, variant, drawId, ContestSource.Generated, planned);
    }

    /// <summary>
    /// A draft that replaces a pairing's cancelled contest (<c>fixture.create</c>, D7), with the pairing's own sides. The use
    /// case refuses a pairing whose contests aren't all cancelled first.
    /// </summary>
    public static Contest Replace(Guid competitionId, Guid editionId, string variant, Guid drawId, PlannedContest planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        if (planned.PairingId is null)
        {
            throw new ArgumentException("A replacement plays a pairing.", nameof(planned));
        }

        return Create(competitionId, editionId, variant, drawId, ContestSource.Manual, planned);
    }

    /// <summary>An extra draft between two different entrants, of no pairing (<c>fixture.create</c>, D7).</summary>
    public static Contest AddByHand(Guid competitionId, Guid editionId, string variant, Guid drawId, PlannedContest planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        if (planned.PairingId is not null || planned.Home.RegistrationId is null || planned.Away.RegistrationId is null
            || planned.Home.RegistrationId == planned.Away.RegistrationId)
        {
            throw new ArgumentException("An extra contest has two different entrants and no pairing.", nameof(planned));
        }

        return Create(competitionId, editionId, variant, drawId, ContestSource.Manual, planned);
    }

    /// <summary>
    /// Replaces a draft's schedule and venue in place (<c>fixture.schedule</c>, D8), keeping no version; null clears either.
    /// The use case refuses a published contest first.
    /// </summary>
    public void ScheduleDraft(ContestSchedule? schedule, Guid? venueId)
    {
        if (Publication != FixturePublication.Draft)
        {
            throw new InvalidOperationException("Only a draft's schedule is edited in place.");
        }

        SetSchedule(schedule, venueId);
    }

    /// <summary>
    /// <c>DRAFT → PUBLISHED</c> (<c>fixture.publish</c>, D12): its schedule becomes version 1. The use case refuses a
    /// published contest and an undated one first.
    /// </summary>
    public void Publish(ICurrentActor actor, DateTimeOffset now)
    {
        if (Publication != FixturePublication.Draft || CurrentSchedule is not { } schedule)
        {
            throw new InvalidOperationException("Only a dated draft is published.");
        }

        Publication = FixturePublication.Published;
        PublishedAt = now;
        ScheduleVersion = 1;
        _scheduleVersions.Add(new ContestScheduleVersion(Id, 1, schedule, VenueId, reason: null, publicNote: null, actor, now));
    }

    /// <summary>
    /// Moves a published contest that hasn't started to another time, venue or both (<c>fixture.reschedule</c>, D13): the
    /// next schedule version, with its reason; earlier ones stay as they are. A postponed one, its stored versions loaded,
    /// is on again, also at its last time. The use case refuses any other contest and an unchanged schedule first. Raises
    /// <see cref="ContestMoved"/>, after <see cref="ContestStatusMoved"/> for a postponed one.
    /// </summary>
    public void Reschedule(ContestSchedule schedule, Guid? venueId, string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!CanReschedule || ScheduleVersion is not { } version)
        {
            throw new InvalidOperationException("Only a published contest that hasn't started, or is postponed, is rescheduled.");
        }

        var oldStartsAt = StartsAt
            ?? _scheduleVersions.SingleOrDefault(v => v.Version == version)?.StartsAt
            ?? throw new InvalidOperationException("Load a postponed contest's schedule versions first.");

        if (IsAt(schedule, venueId))
        {
            throw new ArgumentException("A reschedule changes the time or the venue.", nameof(schedule));
        }

        var oldVenueId = VenueId;
        SetSchedule(schedule, venueId);
        ScheduleVersion = version + 1;
        _scheduleVersions.Add(new ContestScheduleVersion(Id, version + 1, schedule, venueId, reason.Trim(), NoteOf(publicNote), actor, now));
        if (Status != ContestStatus.NotStarted)
        {
            MoveTo(ContestStatus.NotStarted, reason, publicNote, actor, now);
        }

        Raise(new ContestMoved(Id, CompetitionId, EditionId, version + 1, oldStartsAt, oldVenueId, schedule.StartsAt, venueId, now));
    }

    /// <summary>
    /// <c>NOT_STARTED | DELAYED → POSTPONED</c> (<c>contest.postpone</c>, D14): it has no date until rescheduled, and keeps its venue.
    /// The use case refuses a move <see cref="CanChangeTo"/> doesn't allow first. Raises <see cref="ContestStatusMoved"/>.
    /// </summary>
    public void Postpone(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Require(ContestStatus.Postponed);
        SetSchedule(null, VenueId);
        MoveTo(ContestStatus.Postponed, reason, publicNote, actor, now);
    }

    /// <summary>
    /// <c>NOT_STARTED | DELAYED | POSTPONED → CANCELLED</c> (<c>contest.cancel</c>, D14), for good: a replacement is another contest
    /// (D7). Refused and raised as <see cref="Postpone"/>.
    /// </summary>
    public void Cancel(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now) =>
        MoveWithReason(ContestStatus.Cancelled, reason, publicNote, actor, now);

    /// <summary>
    /// <c>NOT_STARTED | DELAYED → LIVE</c> (<c>contest.start</c>, S11 D12), with the rules and the coverage it is played under. The
    /// use case refuses a contest that isn't ready, or whose day hasn't come, first. Raises <see cref="ContestStatusMoved"/>.
    /// </summary>
    public void Start(int rulesVersion, CoverageLevel coverage, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rulesVersion, 1);
        Require(CanStart, ContestStatus.Live);
        (StartedAt, RulesVersion, Coverage) = (now, rulesVersion, coverage);
        MoveTo(ContestStatus.Live, reason: null, publicNote: null, actor, now);
    }

    /// <summary>
    /// <c>NOT_STARTED → DELAYED</c> (<c>contest.delay</c>, S11 D13): it starts later than planned, its schedule unchanged. The use
    /// case refuses a move its status doesn't allow first, here and below. Raises <see cref="ContestStatusMoved"/>.
    /// </summary>
    public void Delay(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now) =>
        MoveWithReason(ContestStatus.Delayed, reason, publicNote, actor, now);

    /// <summary><c>LIVE → INTERRUPTED</c> (<c>contest.interrupt</c>, S11 D13): play stops and is expected to go on.</summary>
    public void Interrupt(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now) =>
        MoveWithReason(ContestStatus.Interrupted, reason, publicNote, actor, now);

    /// <summary><c>INTERRUPTED → SUSPENDED</c> (<c>contest.suspend</c>, S11 D13): it isn't known when play goes on.</summary>
    public void Suspend(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now) =>
        MoveWithReason(ContestStatus.Suspended, reason, publicNote, actor, now);

    /// <summary><c>INTERRUPTED | SUSPENDED → LIVE</c> (<c>contest.resume</c>, S11 D13).</summary>
    public void Resume(ICurrentActor actor, DateTimeOffset now)
    {
        Require(CanResume, ContestStatus.Live);
        MoveTo(ContestStatus.Live, reason: null, publicNote: null, actor, now);
    }

    /// <summary><c>LIVE → ENDED</c> (<c>contest.end</c>, S11 D13). Never before its start, should another server's clock be ahead.</summary>
    public void End(ICurrentActor actor, DateTimeOffset now)
    {
        Require(ContestStatus.Ended);
        EndedAt = now < StartedAt ? StartedAt : now;
        MoveTo(ContestStatus.Ended, reason: null, publicNote: null, actor, now);
    }

    /// <summary>
    /// <c>ENDED → LIVE</c> (<c>contest.reopen</c>, S11 D13): it hadn't ended. What its start fixed stays; the history keeps when it
    /// was ended.
    /// </summary>
    public void Reopen(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Require(CanReopen, ContestStatus.Live);
        EndedAt = null;
        MoveTo(ContestStatus.Live, reason, publicNote, actor, now);
    }

    /// <summary>
    /// <c>LIVE | INTERRUPTED | SUSPENDED → ABANDONED</c> (<c>contest.abandon</c>, S11 D13): it stops for good without ending.
    /// Refused and raised as <see cref="Start"/>.
    /// </summary>
    public void Abandon(string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now) =>
        MoveWithReason(ContestStatus.Abandoned, reason, publicNote, actor, now);

    /// <summary>Whether its day, by the clocks where it is played, is still to come (S11 D12).</summary>
    public bool IsBeforeItsDay(DateTimeOffset now)
    {
        if (this is not { LocalDate: { } day, TimeZone: { } timeZone })
        {
            throw new InvalidOperationException("Only a scheduled contest has a day.");
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(timeZone)).DateTime) < day;
    }

    /// <summary>Whether a published contest can move there now (S10 D14, S11 D13), as far as its status says.</summary>
    public bool CanChangeTo(ContestStatus status) => Publication == FixturePublication.Published && (Status, status) switch
    {
        (ContestStatus.NotStarted, ContestStatus.Delayed) => true,
        (ContestStatus.NotStarted or ContestStatus.Delayed, ContestStatus.Postponed) => true,
        (ContestStatus.NotStarted or ContestStatus.Delayed or ContestStatus.Postponed, ContestStatus.Cancelled) => true,
        (ContestStatus.NotStarted or ContestStatus.Delayed, ContestStatus.Live) => true,
        (ContestStatus.Live, ContestStatus.Interrupted or ContestStatus.Ended) => true,
        (ContestStatus.Interrupted, ContestStatus.Suspended) => true,
        (ContestStatus.Interrupted or ContestStatus.Suspended, ContestStatus.Live) => true,
        (ContestStatus.Live or ContestStatus.Interrupted or ContestStatus.Suspended, ContestStatus.Abandoned) => true,

        // A past contest entered by hand was never started here, so there is nothing to go back to.
        (ContestStatus.Ended, ContestStatus.Live) => StartedAt is not null,
        _ => false,
    };

    /// <summary>Whether it can be rescheduled now (D13).</summary>
    public bool CanReschedule =>
        Publication == FixturePublication.Published && Status is (ContestStatus.NotStarted or ContestStatus.Postponed);

    /// <summary>Whether officials can be assigned and removed now (S11 D5): published, and neither over nor off.</summary>
    public bool CanChangeOfficials => Publication == FixturePublication.Published
        && Status is not (ContestStatus.Ended or ContestStatus.Closed or ContestStatus.Abandoned or ContestStatus.Cancelled);

    /// <summary>Whether play has begun, whatever became of it since.</summary>
    public bool HasStarted => Status is ContestStatus.Live or ContestStatus.Interrupted or ContestStatus.Suspended
        or ContestStatus.Abandoned or ContestStatus.Ended or ContestStatus.Closed;

    /// <summary>Whether its lineups can change now (S11 D8): until it starts.</summary>
    public bool CanChangeLineups => CanStart;

    /// <summary>Whether it is still to start (S11 D12): published, and to be played on a known day.</summary>
    public bool CanStart =>
        CanChangeTo(ContestStatus.Live) && !HasStarted;

    /// <summary>Whether play can go on after a stop (S11 D13).</summary>
    public bool CanResume => CanChangeTo(ContestStatus.Live) && Status is ContestStatus.Interrupted or ContestStatus.Suspended;

    /// <summary>Whether it can be taken back to being played after its end (S11 D13).</summary>
    public bool CanReopen => CanChangeTo(ContestStatus.Live) && Status is ContestStatus.Ended;

    private void MoveWithReason(ContestStatus status, string reason, string? publicNote, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Require(status);
        MoveTo(status, reason, publicNote, actor, now);
    }

    private void Require(ContestStatus status) => Require(CanChangeTo(status), status);

    private void Require(bool allowed, ContestStatus status)
    {
        if (!allowed)
        {
            throw new InvalidOperationException($"A {Publication} contest that is {Status} doesn't become {status}.");
        }
    }

    private void MoveTo(ContestStatus status, string? reason, string? publicNote, ICurrentActor actor, DateTimeOffset now)
    {
        var from = Status;
        Status = status;
        _statusChanges.Add(new ContestStatusChange(Id, from, status, reason?.Trim(), NoteOf(publicNote), actor, now));
        Raise(new ContestStatusMoved(Id, CompetitionId, EditionId, from, status, now));
    }

    private static string? NoteOf(string? publicNote) => string.IsNullOrWhiteSpace(publicNote) ? null : publicNote.Trim();

    /// <summary>Whether it already starts then, at that venue (or at none).</summary>
    public bool IsAt(ContestSchedule schedule, Guid? venueId)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return StartsAt == schedule.StartsAt && VenueId == venueId;
    }

    private void SetSchedule(ContestSchedule? schedule, Guid? venueId)
    {
        StartsAt = schedule?.StartsAt;
        TimeZone = schedule?.TimeZone;
        LocalDate = schedule?.LocalDate;
        PlannedEndAt = schedule?.PlannedEndAt;
        VenueId = venueId;
    }

    private ContestSchedule? CurrentSchedule =>
        this is { StartsAt: { } startsAt, TimeZone: { } timeZone, LocalDate: { } localDate, PlannedEndAt: { } plannedEndAt }
            ? ContestSchedule.Stored(startsAt, timeZone, localDate, plannedEndAt)
            : null;

    private static Contest Create(
        Guid competitionId, Guid editionId, string variant, Guid drawId, ContestSource source, PlannedContest planned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        if (competitionId == Guid.Empty || editionId == Guid.Empty || drawId == Guid.Empty)
        {
            throw new ArgumentException("A contest belongs to a competition, an edition and a draw.", nameof(editionId));
        }

        return new Contest(competitionId, editionId, variant, drawId, source, planned);
    }
}

/// <summary>
/// A side of a contest (<c>operations.contest_participants</c>, tenant-owned, S10 D2): an entrant (its registration and
/// team), or a slot naming the pairing whose winner or loser fills it (S13).
/// </summary>
public sealed class ContestParticipant : Entity, ITenantOwned
{
    private ContestParticipant()
    {
    }

    internal ContestParticipant(Guid contestId, ContestSide side, PlannedSide planned)
        : base(NewId())
    {
        ContestId = contestId;
        Side = side;
        Kind = planned.Kind;
        RegistrationId = planned.RegistrationId;
        TeamId = planned.TeamId;
        SourcePairingCode = planned.SourcePairingCode;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    public ContestSide Side { get; private set; }

    public ParticipantKind Kind { get; private set; }

    public Guid? RegistrationId { get; private set; }

    public Guid? TeamId { get; private set; }

    /// <summary>The earlier pairing's code when <see cref="Kind"/> is a winner or loser of one.</summary>
    public string? SourcePairingCode { get; private set; }
}
