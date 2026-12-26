using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Draws;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// One edition of a competition ("2027", <c>competition.editions</c>, tenant-owned, S09 D3): its ID never changes
/// (AR-23), nor do its competition or its slug (made from the first label, unique in the competition among every status).
/// The label is kept as entered and as a key (<see cref="LabelKeyOf"/>): two editions of one competition that aren't
/// cancelled can't share a key (the use case checks it under a lock). Created <c>DRAFT</c>, with the rules the resolver
/// answered (D5). It moves along <see cref="EditionTransitions"/> (D4); when it first leaves <c>DRAFT</c> its rules
/// freeze into version 1 of <see cref="RulesVersions"/> (D6), and amendments add the next versions (D7). The edition's
/// <c>Rules…</c> members always hold the current rules: the draft's, or the latest version's. The status history and the
/// rules versions are its children (both append-only: only new rows are added, so neither needs loading to change).
/// </summary>
public sealed class Edition : AggregateRoot, ITenantOwned
{
    private readonly List<EditionStatusChange> _statusHistory = [];
    private readonly List<EditionRulesVersion> _rulesVersions = [];
    private readonly List<StructureStatusChange> _structureHistory = [];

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

    /// <summary>The current frozen version (D6), or null while the rules are a draft's.</summary>
    public int? CurrentRulesVersion { get; private set; }

    /// <summary>Whether the rules are frozen: only an amendment changes them now.</summary>
    public bool RulesFrozen => CurrentRulesVersion is not null;

    /// <summary>The structure's state (S09 D13): <c>NONE</c> until a draw runs.</summary>
    public StructureStatus StructureStatus { get; private set; }

    /// <summary>The draw whose stages, rounds and pairings are the structure; null while <c>NONE</c>.</summary>
    public Guid? CurrentDrawId { get; private set; }

    public IReadOnlyList<EditionStatusChange> StatusHistory => _statusHistory;

    /// <summary>The versions added through this instance (the stored ones are read by query, not loaded).</summary>
    public IReadOnlyList<EditionRulesVersion> RulesVersions => _rulesVersions;

    /// <summary>The structure moves added through this instance (the stored ones are read by query, not loaded).</summary>
    public IReadOnlyList<StructureStatusChange> StructureHistory => _structureHistory;

    /// <summary>The current rules as one value.</summary>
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
    /// Changes the edition's details and, while it is a draft, its rules (S09 D5, D6). A cancelled edition takes no
    /// change, and the entry mode changes only in <c>DRAFT</c> before the rules freeze (<c>EDITION_STATUS_INVALID</c>: a
    /// direct-entry draft whose structure was published keeps its mode). Once the rules are frozen, <paramref name="rules"/>
    /// must be the current ones (the same hash): anything else is <c>EDITION_RULES_FROZEN</c>.
    /// </summary>
    public Result Update(EditionDetails details, EditionRules rules)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(rules);
        if (Status == EditionStatus.Cancelled
            || ((Status != EditionStatus.Draft || RulesFrozen) && details.EntryMode != EntryMode))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        if (RulesFrozen && !string.Equals(rules.Hash, RulesHash, StringComparison.Ordinal))
        {
            return Result.Failure(CompetitionsErrors.EditionRulesFrozen);
        }

        Apply(details);
        if (!RulesFrozen)
        {
            Apply(rules);
        }

        return Result.Success();
    }

    /// <summary><c>DRAFT → REGISTRATION_OPEN</c> (D4): only an edition teams register for.</summary>
    public Result OpenRegistration(ICurrentActor actor, DateTimeOffset now) =>
        EntryMode == EditionEntryMode.Registration
            ? MoveTo(EditionStatus.RegistrationOpen, null, actor, now)
            : Result.Failure(CompetitionsErrors.EditionStatusInvalid);

    /// <summary><c>REGISTRATION_OPEN → REGISTRATION_CLOSED</c> (D4).</summary>
    public Result CloseRegistration(ICurrentActor actor, DateTimeOffset now) =>
        MoveTo(EditionStatus.RegistrationClosed, null, actor, now);

    /// <summary>
    /// What the edition lacks to start (S09 D4) with <paramref name="approvedEntrants"/> approved entrants: at least two,
    /// and a published structure. Empty when it is ready.
    /// </summary>
    public IReadOnlyList<StartRequirement> MissingToStart(int approvedEntrants)
    {
        var missing = new List<StartRequirement>();
        if (approvedEntrants < 2)
        {
            missing.Add(StartRequirement.Entrants);
        }

        if (StructureStatus != StructureStatus.Published)
        {
            missing.Add(StartRequirement.Structure);
        }

        return missing;
    }

    /// <summary>
    /// <c>REGISTRATION_CLOSED → IN_PROGRESS</c>, or <c>DRAFT → IN_PROGRESS</c> for a direct-entry edition (S09 D4); any
    /// other move is <c>EDITION_STATUS_INVALID</c>. It needs what <see cref="MissingToStart"/> names
    /// (<c>EDITION_NOT_READY</c> otherwise). A draft's rules freeze as version 1, unless publishing froze them already.
    /// </summary>
    public Result Start(int approvedEntrants, ICurrentActor actor, DateTimeOffset now)
    {
        if (!EditionTransitions.IsAllowed(Status, EditionStatus.InProgress)
            || (Status == EditionStatus.Draft && EntryMode != EditionEntryMode.Direct))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        return MissingToStart(approvedEntrants).Count > 0
            ? Result.Failure(CompetitionsErrors.EditionNotReady)
            : MoveTo(EditionStatus.InProgress, null, actor, now);
    }

    /// <summary>Any status but <c>CANCELLED</c> → <c>CANCELLED</c>, with a reason (D4); the edition keeps everything it had and raises <see cref="EditionBecameCancelled"/>.</summary>
    public Result Cancel(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var moved = MoveTo(EditionStatus.Cancelled, reason.Trim(), actor, now);
        if (moved.IsSuccess)
        {
            Raise(new EditionBecameCancelled(Id, CompetitionId, now));
        }

        return moved;
    }

    /// <summary>
    /// Stores the next rules version with its reason (S09 D7): only in <c>REGISTRATION_OPEN</c>, <c>REGISTRATION_CLOSED</c>
    /// and <c>IN_PROGRESS</c> (<c>EDITION_STATUS_INVALID</c> otherwise), and only when the rules differ from the current
    /// version's (<c>EDITION_RULES_UNCHANGED</c>). The use case resolved <paramref name="rules"/> against the pinned
    /// template and format with the current parameters: only the overrides may differ. Effective from <paramref name="now"/>.
    /// </summary>
    public Result AmendRules(EditionRules rules, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!EditionTransitions.TakesAmendments(Status) || CurrentRulesVersion is not { } current)
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        if (rules.TemplateCode != RulesTemplateCode || rules.TemplateVersion != RulesTemplateVersion
            || rules.FormatCode != RulesFormatCode || rules.FormatVersion != RulesFormatVersion
            || rules.ParametersJson != RulesParametersJson)
        {
            throw new ArgumentException("An amendment changes the overrides only.", nameof(rules));
        }

        if (string.Equals(rules.Hash, RulesHash, StringComparison.Ordinal))
        {
            return Result.Failure(CompetitionsErrors.EditionRulesUnchanged);
        }

        Apply(rules);
        AddRulesVersion(current + 1, reason.Trim(), actor, now);
        return Result.Success();
    }

    /// <summary>
    /// Makes <paramref name="draw"/> the structure (S09 D13): <c>NONE | DRAFT → DRAFT</c>, replacing the current draw (which
    /// stays in the history), with a row of the structure history. A cancelled edition is <c>EDITION_STATUS_INVALID</c>; a
    /// published structure is <c>STAGE_STRUCTURE_STATUS_INVALID</c> until it is reopened.
    /// </summary>
    public Result UseDraw(Draw draw, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(actor);
        if (draw.EditionId != Id)
        {
            throw new ArgumentException("The draw is another edition's.", nameof(draw));
        }

        if (Status == EditionStatus.Cancelled)
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        if (StructureStatus == StructureStatus.Published)
        {
            return Result.Failure(CompetitionsErrors.StageStructureStatusInvalid);
        }

        _structureHistory.Add(new StructureStatusChange(Id, draw.Id, StructureStatus, StructureStatus.Draft, null, actor, now));
        StructureStatus = StructureStatus.Draft;
        CurrentDrawId = draw.Id;
        return Result.Success();
    }

    /// <summary>
    /// Publishes the structure (S09 D13): <c>DRAFT → PUBLISHED</c> with <paramref name="draw"/>, the current draw, which
    /// must match the edition (<paramref name="stale"/> empty, else <c>STAGE_DRAW_STALE</c>). A cancelled edition is
    /// <c>EDITION_STATUS_INVALID</c>; a structure that isn't <c>DRAFT</c> is <c>STAGE_STRUCTURE_STATUS_INVALID</c>. Rules
    /// still a draft's (a direct-entry edition in <c>DRAFT</c>) freeze as version 1 first (D6), so a published structure
    /// never sits on rules that can change. Raises <see cref="StructurePublished"/>.
    /// </summary>
    public Result PublishStructure(Draw draw, IReadOnlyCollection<StaleReason> stale, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(stale);
        ArgumentNullException.ThrowIfNull(actor);
        if (Status == EditionStatus.Cancelled)
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        if (StructureStatus != StructureStatus.Draft)
        {
            return Result.Failure(CompetitionsErrors.StageStructureStatusInvalid);
        }

        if (draw.Id != CurrentDrawId)
        {
            throw new ArgumentException("Only the current draw is published.", nameof(draw));
        }

        if (stale.Count > 0)
        {
            return Result.Failure(CompetitionsErrors.StageDrawStale);
        }

        if (!RulesFrozen)
        {
            AddRulesVersion(1, null, actor, now);
        }

        _structureHistory.Add(new StructureStatusChange(Id, draw.Id, StructureStatus, StructureStatus.Published, null, actor, now));
        StructureStatus = StructureStatus.Published;
        Raise(new StructurePublished(Id, CompetitionId, draw.Id, draw.OutputHash, CurrentRulesVersion!.Value, now));
        return Result.Success();
    }

    /// <summary>
    /// Reopens the published structure, with a reason (S09 D13): <c>PUBLISHED → DRAFT</c>, keeping its draw, so it can be
    /// drawn again; the rules stay frozen. A cancelled edition is <c>EDITION_STATUS_INVALID</c>; a structure that isn't
    /// published is <c>STAGE_STRUCTURE_STATUS_INVALID</c>. The use case
    /// refuses it while a published fixture stands (S10 D15).
    /// </summary>
    public Result ReopenStructure(string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(actor);
        if (Status == EditionStatus.Cancelled)
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        if (StructureStatus != StructureStatus.Published)
        {
            return Result.Failure(CompetitionsErrors.StageStructureStatusInvalid);
        }

        _structureHistory.Add(new StructureStatusChange(
            Id, CurrentDrawId!.Value, StructureStatus, StructureStatus.Draft, reason.Trim(), actor, now));
        StructureStatus = StructureStatus.Draft;
        return Result.Success();
    }

    /// <summary>The slug proposed for an edition labelled <paramref name="label"/>.</summary>
    public static string ProposeSlug(string label) => Slugs.Propose("edition", label);

    /// <summary>The key two labels are compared by: trimmed, inner whitespace collapsed, lower-cased (invariant).</summary>
    public static string LabelKeyOf(string? label) =>
        string.Join(' ', (label ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private Result MoveTo(EditionStatus to, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!EditionTransitions.IsAllowed(Status, to))
        {
            return Result.Failure(CompetitionsErrors.EditionStatusInvalid);
        }

        var from = Status;
        Status = to;
        _statusHistory.Add(new EditionStatusChange(Id, from, to, reason, actor, now));

        // ADR-0006, D6: the rules freeze when the edition first leaves DRAFT, whatever it moves to (owner, S09-T2c plan).
        if (from == EditionStatus.Draft && !RulesFrozen)
        {
            AddRulesVersion(1, null, actor, now);
        }

        return Result.Success();
    }

    private void AddRulesVersion(int version, string? reason, ICurrentActor actor, DateTimeOffset now)
    {
        var previous = CurrentRulesVersion;
        _rulesVersions.Add(new EditionRulesVersion(Id, version, Rules, reason, actor, now));
        CurrentRulesVersion = version;
        Raise(new EditionRulesVersionAdded(Id, CompetitionId, version, previous, RulesHash, now));
    }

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
