using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// One edition of a competition ("2027", <c>competition.editions</c>, tenant-owned, S09 D3): its ID never changes
/// (AR-23), nor do its competition or its slug (made from the first label, unique in the competition among every status).
/// The label is kept as entered and as a key (<see cref="LabelKeyOf"/>): two editions of one competition that aren't
/// cancelled can't share a key (the use case checks it under a lock). Created <c>DRAFT</c>, with the rules the resolver
/// answered (D5). S09-T2c adds the lifecycle, freezing and amending; until then every edition is a draft and an update
/// replaces its details and rules. The status history is its child.
/// </summary>
public sealed class Edition : AggregateRoot, ITenantOwned
{
    private readonly List<EditionStatusChange> _statusHistory = [];

    private Edition()
    {
    }

    private Edition(Guid competitionId, string slug)
        : base(NewId())
    {
        CompetitionId = competitionId;
        Slug = slug;
        Status = EditionStatus.Draft;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid CompetitionId { get; private set; }

    /// <summary>The label as entered, e.g. "2027".</summary>
    public string Label { get; private set; } = string.Empty;

    /// <summary>The label trimmed, its inner whitespace collapsed and lower-cased: what the label check compares.</summary>
    public string LabelKey { get; private set; } = string.Empty;

    public string Slug { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public DateOnly? RegistrationOpensOn { get; private set; }

    public DateOnly? RegistrationClosesOn { get; private set; }

    public EditionEntryMode EntryMode { get; private set; }

    public EditionStatus Status { get; private set; }

    public string RulesTemplateCode { get; private set; } = string.Empty;

    public int RulesTemplateVersion { get; private set; }

    public string RulesFormatCode { get; private set; } = string.Empty;

    public int RulesFormatVersion { get; private set; }

    /// <summary>The format's parameters as sent (a JSON object).</summary>
    public string RulesParametersJson { get; private set; } = "{}";

    /// <summary>The overrides as sent (a JSON object keyed by the template's editable paths).</summary>
    public string RulesOverridesJson { get; private set; } = "{}";

    /// <summary>The draft snapshot's RFC 8785 text, as the resolver wrote it.</summary>
    public string RulesCanonicalJson { get; private set; } = string.Empty;

    /// <summary><c>sha256:</c> and the hex SHA-256 of <see cref="RulesCanonicalJson"/>.</summary>
    public string RulesHash { get; private set; } = string.Empty;

    public IReadOnlyList<EditionStatusChange> StatusHistory => _statusHistory;

    /// <summary>The draft rules as one value.</summary>
    public EditionRules Rules => new(
        RulesTemplateCode, RulesTemplateVersion, RulesFormatCode, RulesFormatVersion, RulesParametersJson, RulesOverridesJson,
        RulesCanonicalJson, RulesHash);

    /// <summary>
    /// A new <c>DRAFT</c> edition of <paramref name="competitionId"/> in the scope's tenant (stamped on save), with the
    /// first row of its status history. The use case has checked the competition, the details' dates, the label, the
    /// quota and the rules, and chosen a free <paramref name="slug"/>.
    /// </summary>
    public static Edition Create(
        Guid competitionId, EditionDetails details, EditionRules rules, string slug, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (competitionId == Guid.Empty)
        {
            throw new ArgumentException("An edition belongs to a competition.", nameof(competitionId));
        }

        if (!Slugs.IsValid(slug))
        {
            throw new ArgumentException("The slug is not valid.", nameof(slug));
        }

        var edition = new Edition(competitionId, slug);
        edition.Apply(details);
        edition.Apply(rules);
        edition._statusHistory.Add(new EditionStatusChange(edition.Id, null, edition.Status, null, actor, now));
        return edition;
    }

    /// <summary>
    /// Replaces a draft's details and rules (S09 D5): the request is resolved again whenever it changes. Only a draft
    /// exists until S09-T2c, which limits the change once the rules are frozen (D6).
    /// </summary>
    public void UpdateDraft(EditionDetails details, EditionRules rules)
    {
        if (Status != EditionStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft edition takes new rules.");
        }

        Apply(details);
        Apply(rules);
    }

    /// <summary>The slug proposed for an edition labelled <paramref name="label"/>.</summary>
    public static string ProposeSlug(string label) => Slugs.Propose("edition", label);

    /// <summary>The key two labels are compared by: trimmed, inner whitespace collapsed, lower-cased (invariant).</summary>
    public static string LabelKeyOf(string? label) =>
        string.Join(' ', (label ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private void Apply(EditionDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Label);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(details.Label.Length, EditionDetails.LabelMaxLength, nameof(details));
        if (details.InvalidDateField() is { } field)
        {
            throw new ArgumentException($"The edition's dates are not valid ({field}).", nameof(details));
        }

        Label = details.Label;
        LabelKey = LabelKeyOf(details.Label);
        StartDate = details.StartDate;
        EndDate = details.EndDate;
        RegistrationOpensOn = details.RegistrationOpensOn;
        RegistrationClosesOn = details.RegistrationClosesOn;
        EntryMode = details.EntryMode;
    }

    private void Apply(EditionRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.TemplateCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.FormatCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.ParametersJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.OverridesJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.CanonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(rules.Hash);
        ArgumentOutOfRangeException.ThrowIfLessThan(rules.TemplateVersion, 1, nameof(rules));
        ArgumentOutOfRangeException.ThrowIfLessThan(rules.FormatVersion, 1, nameof(rules));

        RulesTemplateCode = rules.TemplateCode;
        RulesTemplateVersion = rules.TemplateVersion;
        RulesFormatCode = rules.FormatCode;
        RulesFormatVersion = rules.FormatVersion;
        RulesParametersJson = rules.ParametersJson;
        RulesOverridesJson = rules.OverridesJson;
        RulesCanonicalJson = rules.CanonicalJson;
        RulesHash = rules.Hash;
    }
}
