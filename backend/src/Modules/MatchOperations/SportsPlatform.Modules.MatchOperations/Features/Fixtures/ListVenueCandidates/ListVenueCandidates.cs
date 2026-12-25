using System.Globalization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListVenueCandidates;

/// <summary>The search's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record VenueCandidatesRequest([FromQuery(Name = "q")] string? Q, [FromQuery(Name = "limit")] string? Limit)
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    /// <summary>As the Venues directory's <c>q</c>.</summary>
    public const int SearchMaxLength = 100;

    public static bool TryParseLimit(string value, out int limit) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit is >= 1 and <= MaxLimit;

    /// <summary>The limit; call it only after the validator accepted the request.</summary>
    public int LimitOrDefault() => Limit is null ? DefaultLimit
        : TryParseLimit(Limit, out var limit) ? limit
        : throw new InvalidOperationException("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class VenueCandidatesRequestValidator : AbstractValidator<VenueCandidatesRequest>
{
    public VenueCandidatesRequestValidator()
    {
        RuleFor(request => request.Q)
            .Must(q => !string.IsNullOrWhiteSpace(q))
            .WithMessage("'q' is required.")
            .Must(q => q is null || q.Length <= VenueCandidatesRequest.SearchMaxLength)
            .WithMessage($"'q' is at most {VenueCandidatesRequest.SearchMaxLength} characters.")
            // PostgreSQL refuses a NUL in text, and no name or identifier holds a control character.
            .Must(q => q is null || !q.Any(char.IsControl))
            .WithMessage("'q' can't contain control characters.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || VenueCandidatesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' is a whole number from 1 to {VenueCandidatesRequest.MaxLimit}.");
    }
}

/// <summary>A venue a fixture could be played at. <c>listsVariant</c>: it lists the competition's sport among those it hosts.</summary>
public sealed record VenueCandidateResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string City,
    [property: PersonalData(PersonalDataClass.Public)] string TimeZone,
    [property: PersonalData(PersonalDataClass.Public)] VenueStatus Status,
    [property: PersonalData(PersonalDataClass.Public)] bool ListsVariant);

/// <summary><c>GET …/fixtures/venue-candidates</c>: at most <c>limit</c> venues, and whether more matched.</summary>
public sealed record VenueCandidatesResponse(IReadOnlyList<VenueCandidateResponse> Items, bool HasMore);

/// <summary>
/// The venues a fixture could be played at (<c>fixture.venue_candidates</c>, S10 D19), for a manager of one competition,
/// who holds no tenant-wide <c>venue.read</c>: Registry's <see cref="IVenueDirectory.SearchAsync"/>. Takes no lock.
/// </summary>
public sealed class ListVenueCandidatesHandler(FixtureReader reader, IVenueDirectory venues)
{
    public async Task<Result<VenueCandidatesResponse>> HandleAsync(
        Guid competitionId, Guid editionId, string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (await reader.FindEditionAsync(competitionId, editionId, cancellationToken) is not { } edition)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        var found = await venues.SearchAsync(text.Trim(), edition.Variant, limit, cancellationToken);
        return Result.Success(new VenueCandidatesResponse(
            [
                .. found.Items.Select(v => new VenueCandidateResponse(
                    v.Id, v.Name, v.ShortName, v.City, v.TimeZone, v.Status, v.SupportedVariants.Contains(edition.Variant))),
            ],
            found.HasMore));
    }
}

internal static class ListVenueCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapGet("/venue-candidates", HandleAsync)
        .WithName("ListFixtureVenueCandidates")
        .WithSummary("Search venues for an edition's fixtures")
        .WithDescription(
            "The organisation's venues that are neither closed nor archived, matching `q` (required, at most 100 characters) as " +
            "the Venues directory does: at most `limit` (1–50, default 20), with `hasMore`. Those that list the competition's " +
            "sport come first (`listsVariant`). A temporarily unavailable venue is listed with its status. An edition of another " +
            "competition is FIXTURE_EDITION_NOT_FOUND.")
        .RequireAction(MatchOperationsActions.FixtureVenueCandidates)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .ValidateRequest<VenueCandidatesRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryText("q", 1, VenueCandidatesRequest.SearchMaxLength, required: true)
        .DocumentsQueryInteger("limit", 1, VenueCandidatesRequest.MaxLimit, VenueCandidatesRequest.DefaultLimit)
        .ProducesErrors(CommonErrors.InvalidQuery, MatchOperationsErrors.FixtureEditionNotFound);

    private static async Task<Results<Ok<VenueCandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [AsParameters] VenueCandidatesRequest request,
        ListVenueCandidatesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, request.Q!, request.LimitOrDefault(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}
