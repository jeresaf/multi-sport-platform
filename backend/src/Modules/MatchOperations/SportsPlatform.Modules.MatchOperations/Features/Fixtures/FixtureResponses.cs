using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>
/// A fixture as the admin reads show it (S10 D19). <c>structureChanged</c>: it isn't of the edition's published structure
/// (another draw since, or none published now). <c>entrantRemoved</c>: a side's entrant is no longer one.
/// <c>conflicts</c>: a draft's (D10); a published fixture has none. <c>pairingId</c> is what a replacement for a cancelled
/// fixture is asked by (D7); an extra fixture has none.
/// </summary>
public record FixtureResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] ContestSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureStageResponse Stage,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureRoundResponse Round,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? PairingId,
    [property: PersonalData(PersonalDataClass.Internal)] string? PairingCode,
    [property: PersonalData(PersonalDataClass.Internal)] int Sequence,
    [property: PersonalData(PersonalDataClass.Internal)] FixturePublication Publication,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse? Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] bool StructureChanged,
    [property: PersonalData(PersonalDataClass.Internal)] bool EntrantRemoved,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureConflictResponse> Conflicts,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>A fixture as its own read shows it: as the list, with every version of its schedule and every change
/// of its status, newest first (none for a draft).
/// Every field is a parameter, so OpenAPI lists them all as required.</summary>
public sealed record FixtureDetailResponse(
    Guid Id,
    ContestSource Source,
    FixtureStageResponse Stage,
    FixtureRoundResponse Round,
    Guid? PairingId,
    string? PairingCode,
    int Sequence,
    FixturePublication Publication,
    ContestStatus Status,
    FixtureSideResponse Home,
    FixtureSideResponse Away,
    FixtureScheduleResponse? Schedule,
    FixtureVenueResponse? Venue,
    bool StructureChanged,
    bool EntrantRemoved,
    IReadOnlyList<FixtureConflictResponse> Conflicts,
    uint Version,
    [property: JsonPropertyOrder(1)]
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureScheduleVersionResponse> ScheduleVersions,
    [property: JsonPropertyOrder(2)]
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureStatusChangeResponse> StatusChanges)
    : FixtureResponse(
        Id, Source, Stage, Round, PairingId, PairingCode, Sequence, Publication, Status,
        Home, Away, Schedule, Venue, StructureChanged, EntrantRemoved, Conflicts, Version)
{
    public static FixtureDetailResponse Of(
        FixtureResponse fixture,
        IReadOnlyList<FixtureScheduleVersionResponse> scheduleVersions,
        IReadOnlyList<FixtureStatusChangeResponse> statusChanges)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        return new(
            fixture.Id, fixture.Source, fixture.Stage, fixture.Round, fixture.PairingId, fixture.PairingCode,
            fixture.Sequence, fixture.Publication, fixture.Status, fixture.Home, fixture.Away, fixture.Schedule, fixture.Venue,
            fixture.StructureChanged, fixture.EntrantRemoved, fixture.Conflicts, fixture.Version, scheduleVersions,
            statusChanges);
    }
}

/// <summary>
/// A version of a published fixture's schedule (S10 D13): version 1 from its publication, then one for each reschedule with
/// its <c>reason</c> (never public) and the <c>publicNote</c> fans may read.
/// </summary>
public sealed record FixtureScheduleVersionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] int Version,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] string? PublicNote,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>
/// A change of a published fixture's status (S10 D14): postponed, cancelled, or on again by a reschedule, with its
/// <c>reason</c> (never public; null for a start, S11 D13) and the <c>publicNote</c> fans may read.
/// </summary>
public sealed record FixtureStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus From,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus To,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] string? PublicNote,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>
/// What is wrong with a draft's schedule (S10 D10): <c>severity</c> is whether it stops its publication, and
/// <c>other</c> the contest it clashes with, that fills its slot or whose slot it fills, where there is one.
/// </summary>
public sealed record FixtureConflictResponse(
    [property: PersonalData(PersonalDataClass.Internal)] FixtureConflictCode Code,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictHandling Severity,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictingFixtureResponse? Other);

/// <summary>
/// The other contest of a conflict: a fixture of the same edition, or a published one of any of the tenant's. Its sides are
/// a team, named as on its day, or the pairing whose winner or loser takes the place.
/// </summary>
public sealed record ConflictingFixtureResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] Guid CompetitionId,
    [property: PersonalData(PersonalDataClass.Internal)] string CompetitionName,
    [property: PersonalData(PersonalDataClass.Internal)] Guid EditionId,
    [property: PersonalData(PersonalDataClass.Internal)] string EditionLabel,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictingSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] ConflictingSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse Schedule);

/// <summary>A fixture that can't be published or rescheduled as asked, with its conflicts.</summary>
public sealed record ConflictedFixtureResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureConflictResponse> Conflicts);

/// <summary><c>FIXTURE_CONFLICT</c> and <c>FIXTURE_CONFLICT_REVIEW_REQUIRED</c> (S10 D11): every conflict found, the ones that only warn too.</summary>
public sealed class FixtureConflictProblem : ProblemDetails
{
    public const string ConflictsExtension = "conflicts";

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<ConflictedFixtureResponse>? Conflicts { get; init; }
}

/// <summary>The 422s of a publish: <c>FIXTURE_NOT_SCHEDULED</c> with the undated fixtures, or <c>FIXTURE_CONFLICT_REVIEW_REQUIRED</c>.</summary>
public sealed class PublishFixturesUnprocessableProblem : ProblemDetails
{
    public const string FixturesExtension = "fixtures";

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<Guid>? Fixtures { get; init; }

    [PersonalData(PersonalDataClass.Internal)]
    public IReadOnlyList<ConflictedFixtureResponse>? Conflicts { get; init; }
}

/// <summary>A side of the other contest of a conflict.</summary>
public sealed record ConflictingSideResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ParticipantKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] string? SourcePairingCode);

/// <summary>The stage a fixture or round belongs to: its place in the structure, from 1, and its code.</summary>
public sealed record FixtureStageResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] int Position,
    [property: PersonalData(PersonalDataClass.Internal)] string Code);

/// <summary>The round of its stage: its number in playing order and its code.</summary>
public sealed record FixtureRoundResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] int Number,
    [property: PersonalData(PersonalDataClass.Internal)] string Code);

/// <summary>
/// A side: an entrant with its registration and team (<c>removed</c> when its registration is no longer approved), or the
/// pairing whose winner or loser takes it.
/// </summary>
public sealed record FixtureSideResponse(
    [property: PersonalData(PersonalDataClass.Internal)] ParticipantKind Kind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid? RegistrationId,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureTeamResponse? Team,
    [property: PersonalData(PersonalDataClass.Internal)] bool Removed,
    [property: PersonalData(PersonalDataClass.Internal)] string? SourcePairingCode);

/// <summary>
/// When a fixture is planned: the instant it starts, its day and time (<c>HH:mm</c>) by the clocks of <c>timeZone</c>, and
/// when it should be over by the edition's rules (S10 D9). Null while it has no date.
/// </summary>
public sealed record FixtureScheduleResponse(
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset StartsAt,
    [property: PersonalData(PersonalDataClass.Internal)] DateOnly LocalDate,
    [property: PersonalData(PersonalDataClass.Internal)] string LocalTime,
    [property: PersonalData(PersonalDataClass.Internal)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset PlannedEndAt);

/// <summary>The venue as it is now: it can have closed since it was chosen.</summary>
public sealed record FixtureVenueResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string City,
    [property: PersonalData(PersonalDataClass.Public)] VenueStatus Status);

/// <summary>A team, named as it was on the fixture's day, or as it is today without one.</summary>
public sealed record FixtureTeamResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Code);
