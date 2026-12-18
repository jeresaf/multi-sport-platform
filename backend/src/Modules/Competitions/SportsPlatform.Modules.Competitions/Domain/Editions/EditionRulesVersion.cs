using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// One frozen version of an edition's rules (<c>competition.edition_rules</c>, append-only, tenant-owned; S09 D6, D7,
/// ADR-0006): version 1 is the draft's snapshot when the edition first leaves <c>DRAFT</c>, each amendment adds the next
/// with its reason. It keeps what the edition asked the resolver and the snapshot the resolver answered, byte for byte.
/// <see cref="EffectiveFrom"/> is the instant the version was stored: a contest that starts at or after it plays under it.
/// The reason is free text kept permanently: never personal data.
/// </summary>
public sealed class EditionRulesVersion : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    public EditionRulesVersion(
        Guid editionId, int version, EditionRules rules, string? reason, ICurrentActor actor, DateTimeOffset effectiveFrom)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        if (editionId == Guid.Empty)
        {
            throw new ArgumentException("A rules version belongs to an edition.", nameof(editionId));
        }

        if ((version == 1) != (reason is null))
        {
            throw new ArgumentException("Version 1 has no reason; every amendment has one.", nameof(reason));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        EditionId = editionId;
        Version = version;
        TemplateCode = rules.TemplateCode;
        TemplateVersion = rules.TemplateVersion;
        FormatCode = rules.FormatCode;
        FormatVersion = rules.FormatVersion;
        ParametersJson = rules.ParametersJson;
        OverridesJson = rules.OverridesJson;
        CanonicalJson = rules.CanonicalJson;
        Hash = rules.Hash;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        EffectiveFrom = effectiveFrom;
    }

    private EditionRulesVersion()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid EditionId { get; private set; }

    public int Version { get; private set; }

    public string TemplateCode { get; private set; } = string.Empty;

    public int TemplateVersion { get; private set; }

    public string FormatCode { get; private set; } = string.Empty;

    public int FormatVersion { get; private set; }

    public string ParametersJson { get; private set; } = "{}";

    public string OverridesJson { get; private set; } = "{}";

    public string CanonicalJson { get; private set; } = string.Empty;

    public string Hash { get; private set; } = string.Empty;

    /// <summary>Null for version 1; the amendment's reason otherwise.</summary>
    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset EffectiveFrom { get; private set; }

    /// <summary>The version's rules as one value.</summary>
    public EditionRules Rules => new(
        TemplateCode, TemplateVersion, FormatCode, FormatVersion, ParametersJson, OverridesJson, CanonicalJson, Hash);
}
