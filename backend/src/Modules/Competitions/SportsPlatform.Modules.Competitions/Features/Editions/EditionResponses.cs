using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// An edition as the admin reads it (S09 D18). The label, slug, dates and status are fields the public pages may show
/// (D19); the entry mode, the rules and the version are <c>INTERNAL</c>, so a public read must not reuse this DTO whole.
/// <see cref="Rules"/> is what the edition asked the resolver, with the versions it pinned, in the request's shape (so a
/// read can be sent back as an update), and the snapshot's hash. <see cref="Registrations"/> are the checklist's counts
/// of entrants and of registrations waiting for a decision; <see cref="Rosters"/> counts the entrants' rosters by status
/// (S09-T4a); <see cref="Structure"/> is the structure's status and staleness (S09-T5a).
/// </summary>
public sealed record EditionResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid CompetitionId,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationOpensOn,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? RegistrationClosesOn,
    [property: PersonalData(PersonalDataClass.Internal)] EditionEntryMode EntryMode,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] EditionRulesResponse Rules,
    [property: PersonalData(PersonalDataClass.Internal)] EditionRegistrationCountsResponse Registrations,
    [property: PersonalData(PersonalDataClass.Internal)] EditionRosterCountsResponse Rosters,
    [property: PersonalData(PersonalDataClass.Internal)] EditionStructureResponse Structure,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>
/// The rules an edition asked for (S09 D5–D7): the template and format at the versions used, the format's parameters and
/// the overrides as sent, and the snapshot's hash; <c>currentVersion</c> is the frozen version they are (null while the
/// edition is a draft and its rules can still change).
/// </summary>
public sealed record EditionRulesResponse(
    EditionTemplateResponse Template,
    EditionFormatResponse Format,
    IReadOnlyDictionary<string, ParameterValue> Overrides,
    string Hash,
    int? CurrentVersion);

/// <summary>
/// The edition's registrations counted for its checklist (S09 D18): <c>approved</c> are the entrants; <c>submitted</c> and
/// <c>waitlisted</c> wait for a decision.
/// </summary>
public sealed record EditionRegistrationCountsResponse(int Approved, int Submitted, int Waitlisted);

/// <summary>The entrants' rosters by status (the checklist's "rosters approved"); a withdrawn or disqualified team's isn't counted.</summary>
public sealed record EditionRosterCountsResponse(int Draft, int Submitted, int Approved, int Locked, int Reopened);

public sealed record EditionTemplateResponse(string Code, int Version);

public sealed record EditionFormatResponse(string Code, int Version, IReadOnlyDictionary<string, ParameterValue> Parameters);

/// <summary>An edition in its competition's list (S09 D18): what the competition page shows of it.</summary>
public sealed record EditionSummaryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label,
    [property: PersonalData(PersonalDataClass.Public)] string Slug,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly EndDate,
    [property: PersonalData(PersonalDataClass.Internal)] EditionEntryMode EntryMode,
    [property: PersonalData(PersonalDataClass.Public)] EditionStatus Status);

/// <summary>The edition that already has a label (<c>heldBy</c> with <c>EDITION_LABEL_TAKEN</c>).</summary>
public sealed record EditionHolderResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Label);

/// <summary>
/// The Problem Details of a create or update refused with <c>409</c>, for the OpenAPI document and the generated client:
/// <c>heldBy</c> is present only with <c>EDITION_LABEL_TAKEN</c>.
/// </summary>
public sealed class EditionConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public EditionHolderResponse? HeldBy { get; init; }
}

/// <summary><c>EDITION_NOT_READY</c> (S09 D4): what the edition lacks to start (<c>ENTRANTS</c>, <c>STRUCTURE</c>).</summary>
public sealed class EditionNotReadyProblem : ProblemDetails
{
    public const string MissingExtension = "missing";

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<StartRequirement>? Missing { get; init; }
}

/// <summary>
/// An edition's rules as <c>GET …/rules</c> answers them (S09 D6, D7, D18), all <c>INTERNAL</c> (D19). While the edition is
/// a draft, <c>draft</c> is the snapshot its rules resolve to now and <c>versions</c> is empty; once frozen, <c>draft</c> is
/// null and <c>versions</c> holds every version, newest first, the first of them current.
/// </summary>
public sealed record EditionRulesReadResponse(
    [property: PersonalData(PersonalDataClass.Internal)] bool Frozen,
    [property: PersonalData(PersonalDataClass.Internal)] int? CurrentVersion,
    [property: PersonalData(PersonalDataClass.Internal)] RulesSnapshotResponse? Draft,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<EditionRulesVersionResponse> Versions);

/// <summary>
/// One frozen version of an edition's rules: what was asked of the resolver (as the edition's <c>rules</c>), the reason
/// (null for version 1), when it took effect, who stored it, and the snapshot in the API's names with its hash.
/// </summary>
public sealed record EditionRulesVersionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Version,
    [property: PersonalData(PersonalDataClass.Internal)] EditionTemplateResponse Template,
    [property: PersonalData(PersonalDataClass.Internal)] EditionFormatResponse Format,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyDictionary<string, ParameterValue> Overrides,
    [property: PersonalData(PersonalDataClass.Internal)] string Hash,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset EffectiveFrom,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] RulesSnapshotResponse Snapshot);

/// <summary>
/// The structure's part of the checklist (S09 D13): its status and, while <c>DRAFT</c>, whether the draw no longer matches
/// the edition (<c>GET …/structure</c> says why).
/// </summary>
public sealed record EditionStructureResponse(
    [property: PersonalData(PersonalDataClass.Public)] StructureStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool Stale);
