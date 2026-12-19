using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.ListRegistrations;

/// <summary>The list's query parameters as sent (text, so a bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListRegistrationsRequest([FromQuery(Name = "status")] string? Status)
{
    private static readonly Dictionary<string, RegistrationStatus> _statuses = Enum.GetValues<RegistrationStatus>().ToDictionary(
        value => MessageSerialization.EnumNamingPolicy.ConvertName(value.ToString()), StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Statuses => _statuses.Keys;

    public static bool TryParseStatus(string value, out RegistrationStatus status) => _statuses.TryGetValue(value, out status);
}

/// <summary>The message names the parameter and the accepted values, never echoes what was sent.</summary>
public sealed class ListRegistrationsRequestValidator : AbstractValidator<ListRegistrationsRequest>
{
    public ListRegistrationsRequestValidator() =>
        RuleFor(request => request.Status)
            .Must(status => status is null || ListRegistrationsRequest.TryParseStatus(status, out _))
            .WithMessage($"'status' is one of {string.Join(", ", ListRegistrationsRequest.Statuses)}.");
}

/// <summary>
/// An edition's registrations (S09 D18), oldest first, each with its team named on the edition's start date; with
/// <c>status</c>, only those in it (APPROVED: the entrants). Not paged: an edition has at most its format's entrants
/// and their applications.
/// </summary>
public sealed class ListRegistrationsHandler(RegistrationReader reader)
{
    public async Task<Result<RegistrationListResponse>> HandleAsync(
        Guid competitionId, Guid editionId, RegistrationStatus? status, CancellationToken cancellationToken)
    {
        if (await reader.EditionStartAsync(competitionId, editionId, cancellationToken) is not { } start)
        {
            return CompetitionsErrors.EditionNotFound;
        }

        var items = await reader.ReadAsync(
            editionId,
            start,
            query => status is { } wanted ? query.Where(r => r.Status == wanted) : query,
            withHistory: false,
            cancellationToken);
        return Result.Success(new RegistrationListResponse(items));
    }
}

internal static class ListRegistrationsEndpoint
{
    public static void Map(IEndpointRouteBuilder registrations) => registrations
        .MapGet("", HandleAsync)
        .WithName("ListRegistrations")
        .WithSummary("List an edition's registrations")
        .WithDescription(
            "The edition's registrations, oldest first, as GET …/registrations/{registrationId} answers each one but with an " +
            "empty `history`. `status` keeps only those in one status (APPROVED: the entrants). Not paged. An edition of " +
            "another competition is EDITION_NOT_FOUND.")
        .RequireAction(CompetitionsActions.RegistrationRead)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ValidateRequest<ListRegistrationsRequest>(CommonErrors.InvalidQuery)
        .ProducesErrors(CommonErrors.InvalidQuery, CompetitionsErrors.EditionNotFound);

    private static async Task<Results<Ok<RegistrationListResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [AsParameters] ListRegistrationsRequest request,
        ListRegistrationsHandler handler,
        CancellationToken cancellationToken)
    {
        RegistrationStatus? status = request.Status is { } text && ListRegistrationsRequest.TryParseStatus(text, out var parsed)
            ? parsed
            : null;
        var result = await handler.HandleAsync(competitionId, editionId, status, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
