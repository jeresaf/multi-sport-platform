using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.Competitions.Domain.Competitions;

/// <summary>
/// What a create or an update sets on a competition (S09 D2), checked by the use case: a name with a letter or a digit,
/// lengths within the limits, and a governing organisation of the tenant that isn't archived.
/// </summary>
public sealed record CompetitionDetails(string Name, string? ShortName, Guid? GoverningOrganisationId, string? Description)
{
    public const int NameMaxLength = 100;
    public const int ShortNameMaxLength = 30;
    public const int DescriptionMaxLength = 1000;
    public const int VariantMaxLength = 50;
}

/// <summary>
/// A competition of a tenant in one sport variant (<c>competition.competitions</c>, tenant-owned, S09 D2): its ID never
/// changes (AR-23), nor do its variant (RULE-CMP-002: another sport is another competition) or its slug (made from the
/// first name, unique in the tenant among every status). The name is kept as entered and as a normalised key
/// (<see cref="NameNormaliser"/>): two competitions of one variant whose keys match can't both be out of the archive (the
/// use case checks it under a lock). Editions come with S09-T2. The status history is its child: a new row changes the
/// competition's version.
/// </summary>
public sealed class Competition : AggregateRoot, ITenantOwned
{
    private readonly List<CompetitionStatusChange> _statusHistory = [];

    private Competition()
    {
    }

    private Competition(string variant, string slug)
        : base(NewId())
    {
        Variant = variant;
        Slug = slug;
        Status = CompetitionStatus.Active;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>The sport variant's code (S05), enabled for the tenant when the competition was created; it never changes.</summary>
    public string Variant { get; private set; } = string.Empty;

    /// <summary>The name, e.g. "Metro Football League".</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>The sorted normalised tokens of the name: what the name check compares.</summary>
    public string NameKey { get; private set; } = string.Empty;

    /// <summary>The normalised name with its word order kept: the directory's order.</summary>
    public string SortKey { get; private set; } = string.Empty;

    public string? ShortName { get; private set; }

    public string Slug { get; private set; } = string.Empty;

    /// <summary>An organisation of the tenant (Registry); checked only when a request sets or changes it.</summary>
    public Guid? GoverningOrganisationId { get; private set; }

    public string? Description { get; private set; }

    /// <summary>A <c>PUBLIC</c> media asset of Platform (S09 D20), set and removed by the logo actions.</summary>
    public Guid? LogoAssetId { get; private set; }

    public CompetitionStatus Status { get; private set; }

    public IReadOnlyList<CompetitionStatusChange> StatusHistory => _statusHistory;

    /// <summary>
    /// A new <c>ACTIVE</c> competition in the scope's tenant (stamped on save), with the first row of its status history.
    /// The use case has checked that <paramref name="variant"/> is enabled, checked <paramref name="details"/>, chosen a
    /// free <paramref name="slug"/> and checked the name.
    /// </summary>
    public static Competition Create(
        string variant, CompetitionDetails details, string slug, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(variant.Length, CompetitionDetails.VariantMaxLength, nameof(variant));
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(actor);
        if (!Slugs.IsValid(slug))
        {
            throw new ArgumentException("The slug is not valid.", nameof(slug));
        }

        var competition = new Competition(variant, slug);
        competition.Apply(details);
        competition._statusHistory.Add(new CompetitionStatusChange(competition.Id, null, competition.Status, null, actor, now));
        return competition;
    }

    /// <summary>Replaces the details; an archived competition takes no change (<c>COMPETITION_ARCHIVED</c>).</summary>
    public Result Update(CompetitionDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var accepts = EnsureNotArchived();
        if (accepts.IsFailure)
        {
            return accepts;
        }

        Apply(details);
        return Result.Success();
    }

    /// <summary>
    /// Moves the competition along <see cref="CompetitionTransitions"/> with a reason, adding a history row;
    /// <c>COMPETITION_STATUS_INVALID</c> otherwise. The history must be loaded.
    /// </summary>
    public Result ChangeStatus(CompetitionStatus to, string reason, ICurrentActor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        // Every competition has its creation row: an empty history means the caller didn't load it (a bug, not a refusal).
        if (_statusHistory.Count == 0)
        {
            throw new InvalidOperationException("The competition's status history is not loaded.");
        }

        if (!CompetitionTransitions.IsAllowed(Status, to))
        {
            return Result.Failure(CompetitionsErrors.CompetitionStatusInvalid);
        }

        var from = Status;
        Status = to;
        _statusHistory.Add(new CompetitionStatusChange(Id, from, to, reason.Trim(), actor, now));
        return Result.Success();
    }

    /// <summary><c>COMPETITION_ARCHIVED</c> while archived: an archived competition is kept as it is until unarchived.</summary>
    public Result EnsureNotArchived() => Status == CompetitionStatus.Archived
        ? Result.Failure(CompetitionsErrors.CompetitionArchived)
        : Result.Success();

    /// <summary>Names the new logo and answers the one it replaces; refused while archived.</summary>
    public Result<Guid?> SetLogo(Guid assetId)
    {
        var accepts = EnsureNotArchived();
        if (accepts.IsFailure)
        {
            return accepts.Error;
        }

        var previous = LogoAssetId;
        LogoAssetId = assetId;
        return Result.Success(previous);
    }

    /// <summary>Removes the logo in any status and answers it; <c>COMPETITION_LOGO_NOT_FOUND</c> without one.</summary>
    public Result<Guid> RemoveLogo()
    {
        if (LogoAssetId is not { } assetId)
        {
            return CompetitionsErrors.CompetitionLogoNotFound;
        }

        LogoAssetId = null;
        return Result.Success(assetId);
    }

    /// <summary>The slug proposed for a competition named <paramref name="name"/>.</summary>
    public static string ProposeSlug(string name) => Slugs.Propose("competition", name);

    public static string NameKeyOf(string? name) => NameNormaliser.NameKey(name);

    public static string SortKeyOf(string? name) => NameNormaliser.Normalise(name);

    private void Apply(CompetitionDetails details)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(details.Name.Length, CompetitionDetails.NameMaxLength, nameof(details));
        if (details.ShortName is not null)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(
                details.ShortName.Length, CompetitionDetails.ShortNameMaxLength, nameof(details));
        }

        if (details.Description is not null)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(
                details.Description.Length, CompetitionDetails.DescriptionMaxLength, nameof(details));
        }

        var nameKey = NameKeyOf(details.Name);
        if (nameKey.Length == 0)
        {
            throw new ArgumentException("A competition's name needs a letter or a digit.", nameof(details));
        }

        Name = details.Name;
        NameKey = nameKey;
        SortKey = SortKeyOf(details.Name);
        ShortName = details.ShortName;
        GoverningOrganisationId = details.GoverningOrganisationId;
        Description = details.Description;
    }
}
