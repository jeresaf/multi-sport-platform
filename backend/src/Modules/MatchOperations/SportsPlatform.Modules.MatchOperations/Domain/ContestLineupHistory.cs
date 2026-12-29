using System.Text.Json;
using System.Text.Json.Nodes;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>What made a revision of a lineup.</summary>
public enum LineupRevisionKind
{
    Submit,
    LateChange,
}

/// <summary>
/// A lineup's whole selection as submitted or changed late (<c>operations.contest_lineup_revisions</c>, append-only,
/// tenant-owned, S11 D6), with the rules version it was checked under.
/// </summary>
public sealed class ContestLineupRevision : Entity, ITenantOwned
{
    private ContestLineupRevision()
    {
    }

    internal ContestLineupRevision(ContestLineup lineup, LineupRevisionKind kind, string? reason, ICurrentActor actor, DateTimeOffset now)
        : base(NewId())
    {
        LineupId = lineup.Id;
        Revision = lineup.Revision;
        Kind = kind;
        RulesVersion = lineup.RulesVersion ?? throw new ArgumentException("A revision was checked under the rules.", nameof(lineup));
        ShortConfirmed = lineup.ShortConfirmed;
        CanonicalJson = Write(lineup.ToSelection());
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = now;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid LineupId { get; private set; }

    /// <summary>From 1, one more each time.</summary>
    public int Revision { get; private set; }

    public LineupRevisionKind Kind { get; private set; }

    public int RulesVersion { get; private set; }

    public bool ShortConfirmed { get; private set; }

    /// <summary>The selection as canonical JSON: IDs and codes only, each list in its order.</summary>
    public string CanonicalJson { get; private set; } = string.Empty;

    /// <summary>Of a late change only; kept permanently: never personal data.</summary>
    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The selection it keeps.</summary>
    public LineupSelection ToSelection() => JsonSerializer.Deserialize<LineupSelection>(CanonicalJson, JsonSerializerOptions.Web)!;

    private static string Write(LineupSelection selection)
    {
        return SportsConfiguration.Contracts.Hashing.CanonicalJson.Serialize(new JsonObject
        {
            ["starters"] = PlayersOf(selection.Starters),
            ["bench"] = PlayersOf(selection.Bench),
            ["staff"] = new JsonArray([.. selection.Staff.Select(s => new JsonObject { ["personId"] = s.PersonId.ToString(), ["role"] = s.Role })]),
        });

        static JsonArray PlayersOf(IReadOnlyList<SelectedPlayer> players) => new([.. players.Select(p => new JsonObject
        {
            ["personId"] = p.PersonId.ToString(),
            ["rosterEntryId"] = p.RosterEntryId.ToString(),
            ["shirtNumber"] = p.ShirtNumber,
            ["position"] = p.Position,
            ["specialRoles"] = new JsonArray([.. p.SpecialRoles.Select(r => JsonValue.Create(r))]),
        })]);
    }
}

/// <summary>One move of a lineup (<c>operations.contest_lineup_status_changes</c>, append-only, tenant-owned, S11 D6).</summary>
public sealed class ContestLineupStatusChange : Entity, ITenantOwned
{
    private ContestLineupStatusChange()
    {
    }

    internal ContestLineupStatusChange(
        Guid lineupId, int revision, LineupStatus from, LineupStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
        : base(NewId())
    {
        LineupId = lineupId;
        Revision = revision;
        FromStatus = from;
        ToStatus = to;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = now;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid LineupId { get; private set; }

    /// <summary>The revision that moved.</summary>
    public int Revision { get; private set; }

    public LineupStatus FromStatus { get; private set; }

    public LineupStatus ToStatus { get; private set; }

    /// <summary>Of a return only; kept permanently: never personal data.</summary>
    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
