using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>Where a lineup is (docs/domain/state-machines.md, Lineup).</summary>
public enum LineupStatus
{
    Draft,
    Submitted,
    Approved,
    Locked,
}

/// <summary>Whether a player starts the contest or waits on the bench.</summary>
public enum LineupRole
{
    Starter,
    Bench,
}

/// <summary>A player as selected: their roster entry, and what they wear, play and hold (<c>CAPTAIN</c>) in this contest.</summary>
public sealed record SelectedPlayer(
    Guid PersonId, Guid RosterEntryId, string? ShirtNumber, string? Position, IReadOnlyList<string> SpecialRoles);

/// <summary>A staff member as selected, in one of their roles at the team.</summary>
public sealed record SelectedStaff(Guid PersonId, string Role);

/// <summary>A whole selection, each list in its own order.</summary>
public sealed record LineupSelection(
    IReadOnlyList<SelectedPlayer> Starters, IReadOnlyList<SelectedPlayer> Bench, IReadOnlyList<SelectedStaff> Staff);

/// <summary>
/// One side's lineup for a contest (<c>operations.contest_lineups</c>, tenant-owned, S11 D6): the entrant's current selection,
/// created by its first save. The registration, team, people and roster entries are other modules', so they have no foreign key.
/// </summary>
public sealed class ContestLineup : AggregateRoot, ITenantOwned
{
    private readonly List<ContestLineupPlayer> _players = [];
    private readonly List<ContestLineupStaff> _staff = [];
    private readonly List<ContestLineupRevision> _revisions = [];
    private readonly List<ContestLineupStatusChange> _statusChanges = [];

    private ContestLineup()
    {
    }

    private ContestLineup(Guid contestId, ContestSide side, Guid registrationId, Guid teamId)
        : base(NewId())
    {
        ContestId = contestId;
        Side = side;
        RegistrationId = registrationId;
        TeamId = teamId;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    public ContestSide Side { get; private set; }

    public Guid RegistrationId { get; private set; }

    public Guid TeamId { get; private set; }

    public LineupStatus Status { get; private set; }

    /// <summary>The number of the last selection submitted or changed late; 0 until the first submission.</summary>
    public int Revision { get; private set; }

    /// <summary>
    /// The edition's rules version of its last submission, approval or late change; null until the first submission. A late change
    /// that changes nothing leaves it.
    /// </summary>
    public int? RulesVersion { get; private set; }

    /// <summary>Whether whoever submitted it confirmed that the team is short of starters (Q97).</summary>
    public bool ShortConfirmed { get; private set; }

    /// <summary>In no particular order: each has its place among the starters or the bench.</summary>
    public IReadOnlyList<ContestLineupPlayer> Players => _players;

    /// <summary>In no particular order: each has its place.</summary>
    public IReadOnlyList<ContestLineupStaff> Staff => _staff;

    /// <summary>The revisions made through this instance (the stored ones are read by query, not loaded).</summary>
    public IReadOnlyList<ContestLineupRevision> Revisions => _revisions;

    /// <summary>The moves made through this instance (the stored ones are read by query, not loaded).</summary>
    public IReadOnlyList<ContestLineupStatusChange> StatusChanges => _statusChanges;

    /// <summary>The selection as saved, each list in its order.</summary>
    public LineupSelection ToSelection()
    {
        return new(In(LineupRole.Starter), In(LineupRole.Bench), [.. _staff.OrderBy(s => s.Sequence).Select(s => new SelectedStaff(s.PersonId, s.Role))]);

        List<SelectedPlayer> In(LineupRole role) =>
        [
            .. _players.Where(p => p.Role == role).OrderBy(p => p.Sequence)
                .Select(p => new SelectedPlayer(p.PersonId, p.RosterEntryId, p.ShirtNumber, p.Position, p.SpecialRoles)),
        ];
    }

    /// <summary>An empty draft for a side whose entrant is known (<c>lineup.update</c>, the first save).</summary>
    public static ContestLineup Create(ContestParticipant participant)
    {
        ArgumentNullException.ThrowIfNull(participant);
        return participant is { RegistrationId: { } registrationId, TeamId: { } teamId }
            ? new ContestLineup(participant.ContestId, participant.Side, registrationId, teamId)
            : throw new ArgumentException("Only an entrant has a lineup, not a slot.", nameof(participant));
    }

    /// <summary>
    /// Replaces a draft's selection whole (<c>lineup.update</c>, D7); it may be incomplete. The use case refuses any other
    /// status, and people or codes that don't belong, first. False when it is the selection already.
    /// </summary>
    public bool Replace(LineupSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (Status != LineupStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft's selection is replaced.");
        }

        return ReplaceSelection(selection);
    }

    private bool ReplaceSelection(LineupSelection selection)
    {
        List<ContestLineupPlayer> players =
        [
            .. selection.Starters.Select((p, i) => new ContestLineupPlayer(Id, LineupRole.Starter, i + 1, p)),
            .. selection.Bench.Select((p, i) => new ContestLineupPlayer(Id, LineupRole.Bench, i + 1, p)),
        ];
        List<ContestLineupStaff> staff = [.. selection.Staff.Select((s, i) => new ContestLineupStaff(Id, i + 1, s))];
        if (players.Select(p => p.PersonId).Distinct().Count() != players.Count || staff.Select(s => (s.PersonId, s.Role)).Distinct().Count() != staff.Count)
        {
            throw new ArgumentException("A person plays once, and is staff once in a role.", nameof(selection));
        }

        if (players.Select(p => p.Content).ToHashSet().SetEquals(_players.Select(p => p.Content))
            && staff.Select(s => s.Content).ToHashSet().SetEquals(_staff.Select(s => s.Content)))
        {
            return false;
        }

        _players.Clear();
        _players.AddRange(players);
        _staff.Clear();
        _staff.AddRange(staff);
        return true;
    }

    /// <summary>
    /// A draft goes to the competition, or straight to approved when the rules ask for no approval (<c>lineup.submit</c>, D8), and
    /// its selection is kept as the next revision. The use case has checked it; <paramref name="entries"/> are the players' roster
    /// entries now, which differ from those saved for someone taken off the roster and added again.
    /// </summary>
    public void Submit(
        IReadOnlyDictionary<Guid, Guid> entries, bool requiresApproval, int rulesVersion, bool isShort, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Expect(LineupStatus.Draft);
        MoveToEntries(entries);
        Revision++;
        RulesVersion = rulesVersion;
        ShortConfirmed = isShort;
        _revisions.Add(new ContestLineupRevision(this, LineupRevisionKind.Submit, null, actor, now));
        MoveTo(requiresApproval ? LineupStatus.Submitted : LineupStatus.Approved, null, actor, now);
    }

    /// <summary>The competition accepts it, checked again (<c>lineup.approve</c>, D8). The revision stays as submitted.</summary>
    public void Approve(IReadOnlyDictionary<Guid, Guid> entries, int rulesVersion, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        Expect(LineupStatus.Submitted);
        MoveToEntries(entries);
        RulesVersion = rulesVersion;
        MoveTo(LineupStatus.Approved, null, actor, now);
    }

    /// <summary>Back to draft with its selection, to be changed and submitted again (<c>lineup.return</c>, D8).</summary>
    public void Return(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(actor);
        Expect(LineupStatus.Submitted, LineupStatus.Approved);
        ShortConfirmed = false;
        MoveTo(LineupStatus.Draft, reason.Trim(), actor, now);
    }

    /// <summary>
    /// The contest starts, so the approved selection is the one played, whatever has changed since (S11 D8, D12).
    /// <paramref name="entries"/> are the players' roster entries now, as for <see cref="Submit"/>. A player without one, let play
    /// by an override, keeps the entry they were selected with.
    /// </summary>
    public void Lock(IReadOnlyDictionary<Guid, Guid> entries, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(actor);
        Expect(LineupStatus.Approved);
        foreach (var player in _players)
        {
            player.MoveToEntry(entries.GetValueOrDefault(player.PersonId, player.RosterEntryId));
        }

        MoveTo(LineupStatus.Locked, null, actor, now);
    }

    /// <summary>
    /// Replaces an approved lineup's selection before the start (<c>lineup.late_change</c>, D8): it stays approved, and the new
    /// selection is the next revision. The use case has checked it, and its entries are the players' now. False, with nothing
    /// kept, when neither the selection nor the confirmation of a short team changes.
    /// </summary>
    public bool ChangeLate(LineupSelection selection, int rulesVersion, bool isShort, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(actor);
        Expect(LineupStatus.Approved);
        if (!ReplaceSelection(selection) && ShortConfirmed == isShort)
        {
            return false;
        }

        Revision++;
        RulesVersion = rulesVersion;
        ShortConfirmed = isShort;
        _revisions.Add(new ContestLineupRevision(this, LineupRevisionKind.LateChange, reason.Trim(), actor, now));
        return true;
    }

    private void MoveTo(LineupStatus status, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        _statusChanges.Add(new ContestLineupStatusChange(Id, Revision, Status, status, reason, actor, now));
        Status = status;
    }

    private void MoveToEntries(IReadOnlyDictionary<Guid, Guid> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var player in _players)
        {
            player.MoveToEntry(entries[player.PersonId]);
        }
    }

    private void Expect(params ReadOnlySpan<LineupStatus> statuses)
    {
        if (!statuses.Contains(Status))
        {
            throw new InvalidOperationException($"A {Status} lineup doesn't move that way; the use case refuses it first.");
        }
    }
}

/// <summary>A selected player (<c>operations.contest_lineup_players</c>, tenant-owned, S11 D6), changed only through the lineup.</summary>
public sealed class ContestLineupPlayer : Entity, ITenantOwned
{
    public const int ShirtNumberMaxLength = 3;

    private ContestLineupPlayer()
    {
    }

    internal ContestLineupPlayer(Guid lineupId, LineupRole role, int sequence, SelectedPlayer selected)
        : base(NewId())
    {
        if (selected.PersonId == Guid.Empty || selected.RosterEntryId == Guid.Empty)
        {
            throw new ArgumentException("A selected player has a roster entry.", nameof(selected));
        }

        LineupId = lineupId;
        Role = role;
        Sequence = sequence;
        PersonId = selected.PersonId;
        RosterEntryId = selected.RosterEntryId;
        ShirtNumber = selected.ShirtNumber;
        Position = selected.Position;
        SpecialRoles = [.. selected.SpecialRoles.Order(StringComparer.Ordinal)];
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid LineupId { get; private set; }

    public Guid PersonId { get; private set; }

    /// <summary>The person's entry on the team's roster when selected (Competitions').</summary>
    public Guid RosterEntryId { get; private set; }

    public LineupRole Role { get; private set; }

    /// <summary>The place among the starters or on the bench, from 1.</summary>
    public int Sequence { get; private set; }

    /// <summary>One to three digits as text; it may differ from the roster's, and no two of a lineup are the same.</summary>
    public string? ShirtNumber { get; private set; }

    /// <summary>A position code of the sport definition the contest's rules pin.</summary>
    public string? Position { get; private set; }

    /// <summary>Codes of the definition's <c>special_roles</c>, in code order: a sport may let one player hold several.</summary>
    public string[] SpecialRoles { get; private set; } = [];

    internal void MoveToEntry(Guid rosterEntryId) => RosterEntryId = rosterEntryId;

    internal (LineupRole, int, Guid, Guid, string?, string?, string) Content =>
        (Role, Sequence, PersonId, RosterEntryId, ShirtNumber, Position, string.Join(',', SpecialRoles));
}

/// <summary>A selected staff member (<c>operations.contest_lineup_staff</c>, tenant-owned, S11 D6), changed only through the lineup.</summary>
public sealed class ContestLineupStaff : Entity, ITenantOwned
{
    private ContestLineupStaff()
    {
    }

    internal ContestLineupStaff(Guid lineupId, int sequence, SelectedStaff selected)
        : base(NewId())
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selected.Role);
        if (selected.PersonId == Guid.Empty)
        {
            throw new ArgumentException("A selected staff member is a person.", nameof(selected));
        }

        LineupId = lineupId;
        Sequence = sequence;
        PersonId = selected.PersonId;
        Role = selected.Role;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid LineupId { get; private set; }

    public Guid PersonId { get; private set; }

    /// <summary>A <c>staff_roles</c> code, as in the person's assignment at the team.</summary>
    public string Role { get; private set; } = string.Empty;

    public int Sequence { get; private set; }

    internal (int, Guid, string) Content => (Sequence, PersonId, Role);
}
