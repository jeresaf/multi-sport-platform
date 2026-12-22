using System.Text.Json;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

namespace SportsPlatform.Modules.Competitions.Domain.Draws;

/// <summary>
/// One run of the draw for an edition (<c>competition.draws</c>, append-only, tenant-owned, S09 D13): what the generator
/// was given (the entrants as registration IDs in order, a null for a bye; every parameter; the seed; the format at its
/// exact version), its <see cref="OutputHash"/>, and the stages, rounds and pairings it answered as children, written once
/// with the draw. What the draw read from the edition's rules (the template and the format's parameters there) is kept
/// apart from what the generator was given, since an override hands it <c>MANUAL</c> seeding: staleness compares the
/// rules. Every draw stays; the edition names its current one.
/// </summary>
public sealed class Draw : Entity, ITenantOwned
{
    public const int CodeMaxLength = 50;
    public const int ReasonMaxLength = 500;

    private readonly List<Guid?> _entrants = [];
    private readonly List<Stage> _stages = [];

    private Draw()
    {
    }

    private Draw(Guid editionId, DrawKind kind, DrawRules rules, GeneratedFormat generated, string? reason, Guid drawnBy, DateTimeOffset drawnAt)
        : base(NewId())
    {
        EditionId = editionId;
        Kind = kind;
        Seeding = generated.Parameters.TryGetValue(FormatParameters.Seeding, out var seeding) ? seeding.Choice : null;
        _entrants.AddRange(generated.Entrants.Select(key => key is null ? (Guid?)null : Guid.Parse(key)));
        ParametersJson = JsonOf(generated.Parameters);
        Seed = generated.Seed;
        FormatCode = generated.FormatCode;
        FormatVersion = generated.FormatVersion;
        RulesTemplateCode = rules.TemplateCode;
        RulesTemplateVersion = rules.TemplateVersion;
        RulesParametersJson = JsonOf(rules.FormatParameters);
        OutputHash = generated.OutputHash;
        Reason = reason;
        DrawnBy = drawnBy;
        DrawnAt = drawnAt;
        for (var i = 0; i < generated.Stages.Count; i++)
        {
            _stages.Add(new Stage(Id, i + 1, generated.Stages[i]));
        }
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>Set by the database (an identity column): the order draws were made in.</summary>
    public long Sequence { get; private set; }

    public Guid EditionId { get; private set; }

    public DrawKind Kind { get; private set; }

    /// <summary>The <c>seeding</c> the generator was given (<c>MANUAL</c> for an override); null for a format without one.</summary>
    public string? Seeding { get; private set; }

    /// <summary>The entrants' registration IDs in the order the generator was given them; a null is a bye.</summary>
    public IReadOnlyList<Guid?> Entrants => _entrants;

    /// <summary>Every parameter the generator was given (a JSON object by code).</summary>
    public string ParametersJson { get; private set; } = "{}";

    /// <summary>The seed: drawn by the server for <c>RANDOM</c>, 0 otherwise.</summary>
    public ulong Seed { get; private set; }

    public string FormatCode { get; private set; } = string.Empty;

    public int FormatVersion { get; private set; }

    public string RulesTemplateCode { get; private set; } = string.Empty;

    public int RulesTemplateVersion { get; private set; }

    /// <summary>The format's parameters in the edition's rules when the draw ran (a JSON object by code).</summary>
    public string RulesParametersJson { get; private set; } = "{}";

    /// <summary>The generator's <c>sha256:</c> hash of the whole draw (inputs and structure).</summary>
    public string OutputHash { get; private set; } = string.Empty;

    /// <summary>An override's reason (kept permanently, no personal data); null for a run.</summary>
    public string? Reason { get; private set; }

    public Guid DrawnBy { get; private set; }

    public DateTimeOffset DrawnAt { get; private set; }

    public IReadOnlyList<Stage> Stages => _stages;

    /// <summary>Every parameter the generator was given.</summary>
    public IReadOnlyDictionary<string, ParameterValue> Parameters => ValuesOf(ParametersJson);

    /// <summary>The format's parameters in the edition's rules when the draw ran.</summary>
    public IReadOnlyDictionary<string, ParameterValue> RulesParameters => ValuesOf(RulesParametersJson);

    /// <summary>
    /// The draw <paramref name="generated"/> answered for <paramref name="editionId"/>, read from <paramref name="rules"/>.
    /// An override needs a reason; a run has none.
    /// </summary>
    public static Draw Record(
        Guid editionId, DrawKind kind, DrawRules rules, GeneratedFormat generated, string? reason, Guid drawnBy, DateTimeOffset drawnAt)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(generated);
        if (editionId == Guid.Empty)
        {
            throw new ArgumentException("A draw belongs to an edition.", nameof(editionId));
        }

        var trimmed = reason?.Trim();
        if ((kind == DrawKind.Override) != !string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("An override has a reason and a run has none.", nameof(reason));
        }

        if (trimmed is not null)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, ReasonMaxLength, nameof(reason));
        }

        return new Draw(editionId, kind, rules, generated, trimmed, drawnBy, drawnAt);
    }

    /// <summary>The generator's input this draw was made from: re-running it gives <see cref="OutputHash"/> again (Q34).</summary>
    public FormatGenerationInput Input() =>
        new([.. _entrants.Select(id => id?.ToString())], Parameters, Seed);

    private static string JsonOf(IReadOnlyDictionary<string, ParameterValue> values) =>
        JsonSerializer.Serialize(values.OrderBy(v => v.Key, StringComparer.Ordinal).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal));

    // Written by this class from parameters the generator read, so each value reads again.
    private static Dictionary<string, ParameterValue> ValuesOf(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, ParameterValue>>(json)
            ?? throw new InvalidOperationException("A draw's stored parameters are a JSON object.");
}

/// <summary>Whether a draw ran on the format's own seeding or was a manual order given by hand (S09 D13).</summary>
public enum DrawKind
{
    Run,
    Override,
}

/// <summary>What a draw read from the edition's rules: the template at its version and the format's parameters there.</summary>
public sealed record DrawRules(string TemplateCode, int TemplateVersion, IReadOnlyDictionary<string, ParameterValue> FormatParameters);
