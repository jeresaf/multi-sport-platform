using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Rosters;

/// <summary>
/// One row of a roster's status history (<c>competition.roster_status_changes</c>, append-only, tenant-owned, S09 D9).
/// <see cref="FromStatus"/> is null only on the row written when the roster is created. The reason (a return's notes, a
/// reopening's reason) is free text kept permanently: never personal data.
/// </summary>
public sealed class RosterStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of a roster's history; the roster writes one with every status change.</summary>
    public RosterStatusChange(
        Guid rosterId, RosterStatus? fromStatus, RosterStatus toStatus, string? reason, ICurrentActor actor, DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (rosterId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to a roster.", nameof(rosterId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        RosterId = rosterId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private RosterStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid RosterId { get; private set; }

    public RosterStatus? FromStatus { get; private set; }

    public RosterStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>
    /// <paramref name="changes"/> in the order they happened. A submit that goes straight on to approved writes two rows at
    /// the same instant, and version 7 IDs made in one millisecond aren't ordered, so the history is read as the chain it
    /// is: from the creation row, each next row starts where the previous one ended (the earliest such row first).
    /// </summary>
    public static IReadOnlyList<RosterStatusChange> InOrder(IEnumerable<RosterStatusChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var remaining = changes.OrderBy(c => c.OccurredAt).ThenBy(c => c.Id).ToList();
        var ordered = new List<RosterStatusChange>(remaining.Count);
        RosterStatus? current = null;
        while (remaining.Count > 0)
        {
            // Never stuck on a history that doesn't chain: the earliest remaining row comes next.
            var next = remaining.FirstOrDefault(c => c.FromStatus == current) ?? remaining[0];
            ordered.Add(next);
            remaining.Remove(next);
            current = next.ToStatus;
        }

        return ordered;
    }
}
