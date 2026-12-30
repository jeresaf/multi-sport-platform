using Microsoft.AspNetCore.Http;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary>
/// A published contest as its own page shows it (S11 D2). <c>schedule</c> is null while it is postponed, or when it was cancelled then. <c>startingSoon</c> and
/// <c>late</c> are derived, as of the answer. <c>rulesVersion</c>: the version of the edition's rules in force at its planned
/// start, or the current one without a schedule; once that has passed and it is still to start, the one in force now.
/// It is fixed at the start, with <c>startedAt</c> and <c>coverage</c>, null before it; <c>endedAt</c> is null until it has ended, and
/// when it was abandoned. <c>readiness</c> is null unless it is still to start. The histories are newest first.
/// </summary>
public sealed record ContestResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] ContestCompetitionResponse Competition,
    [property: PersonalData(PersonalDataClass.Internal)] ContestEditionResponse Edition,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureStageResponse Stage,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureRoundResponse Round,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Home,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureSideResponse Away,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureScheduleResponse? Schedule,
    [property: PersonalData(PersonalDataClass.Internal)] FixtureVenueResponse? Venue,
    [property: PersonalData(PersonalDataClass.Internal)] ContestStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] bool StartingSoon,
    [property: PersonalData(PersonalDataClass.Internal)] bool Late,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? StartedAt,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset? EndedAt,
    [property: PersonalData(PersonalDataClass.Internal)] int RulesVersion,
    [property: PersonalData(PersonalDataClass.Internal)] CoverageLevel? Coverage,
    [property: PersonalData(PersonalDataClass.Internal)] ContestReadinessResponse? Readiness,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureScheduleVersionResponse> ScheduleVersions,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<FixtureStatusChangeResponse> StatusChanges,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    /// <summary>Sends <see cref="Version"/> as the <c>ETag</c>.</summary>
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

public sealed record ContestCompetitionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string Name,
    [property: PersonalData(PersonalDataClass.Internal)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Internal)] string Variant);

public sealed record ContestEditionResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] string Label);
