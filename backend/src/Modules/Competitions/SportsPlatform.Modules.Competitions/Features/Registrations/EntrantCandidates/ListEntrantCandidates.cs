using System.Globalization;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Competitions;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;

namespace SportsPlatform.Modules.Competitions.Features.Registrations.EntrantCandidates;

/// <summary>The search's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record EntrantCandidatesRequest([FromQuery(Name = "q")] string? Q, [FromQuery(Name = "limit")] string? Limit)
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    /// <summary>As the Teams directory's <c>q</c>.</summary>
    public const int SearchMaxLength = 100;

    public static bool TryParseLimit(string value, out int limit) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit is >= 1 and <= MaxLimit;

    /// <summary>The limit; call it only after the validator accepted the request.</summary>
    public int LimitOrDefault() => Limit is null ? DefaultLimit
        : TryParseLimit(Limit, out var limit) ? limit
        : throw new InvalidOperationException("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class EntrantCandidatesRequestValidator : AbstractValidator<EntrantCandidatesRequest>
{
    public EntrantCandidatesRequestValidator()
    {
        RuleFor(request => request.Q)
            .Must(q => !string.IsNullOrWhiteSpace(q))
            .WithMessage("'q' is required.")
            .Must(q => q is null || q.Length <= EntrantCandidatesRequest.SearchMaxLength)
            .WithMessage($"'q' is at most {EntrantCandidatesRequest.SearchMaxLength} characters.")
            // PostgreSQL refuses a NUL in text, and no name or identifier holds a control character.
            .Must(q => q is null || !q.Any(char.IsControl))
            .WithMessage("'q' can't contain control characters.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || EntrantCandidatesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' is a whole number from 1 to {EntrantCandidatesRequest.MaxLimit}.");
    }
}

/// <summary>
/// A team that could be entered (S09 D16, D18): its current name, category and status, and its registration for the
/// edition that holds its place (null when none). Every team field is public (S07 D16); the registration is
/// <c>INTERNAL</c>, as the registrations read.
/// </summary>
public sealed record EntrantCandidateResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Name,
    [property: PersonalData(PersonalDataClass.Public)] string? ShortName,
    [property: PersonalData(PersonalDataClass.Public)] string? Code,
    [property: PersonalData(PersonalDataClass.Public)] GenderCategory GenderCategory,
    [property: PersonalData(PersonalDataClass.Public)] AgeGroup AgeGroup,
    [property: PersonalData(PersonalDataClass.Public)] TeamLevel Level,
    [property: PersonalData(PersonalDataClass.Public)] TeamStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] RegistrationHolderResponse? Registration);

/// <summary><c>GET …/entrant-candidates</c>: at most <c>limit</c> teams, and whether more matched.</summary>
public sealed record EntrantCandidatesResponse(IReadOnlyList<EntrantCandidateResponse> Items, bool HasMore);

/// <summary>
/// The direct entry's team search (S09 D16, D18): Registry's <see cref="ITeamDirectory.SearchAsync"/> for the
/// competition's variant (teams that aren't archived, matched as the Teams directory's <c>q</c>, in its order), each with
/// its registration for the edition that holds a place. Suspended and disbanded teams are listed with their status: the
/// entry refuses them. An edition of another competition is not found (D15). Takes no lock.
/// </summary>
public sealed class EntrantCandidatesHandler(CompetitionsDbContext context, ITeamDirectory teams)
{
    public async Task<Result<EntrantCandidatesResponse>> HandleAsync(
        Guid competitionId, Guid editionId, string text, int limit, CancellationToken cancellationToken)
    {
        var variant = await context.Set<Competition>().AsNoTracking()
            .Where(c => c.Id == competitionId)
            .Select(c => c.Variant)
            .SingleOrDefaultAsync(cancellationToken);
        if (variant is null)
        {
            return CompetitionsErrors.CompetitionNotFound;
        }

        if (!await context.Set<Edition>().AnyAsync(e => e.Id == editionId && e.CompetitionId == competitionId, cancellationToken))
        {
            return CompetitionsErrors.EditionNotFound;
        }

        var found = await teams.SearchAsync(text.Trim(), variant, limit, cancellationToken);
        var teamIds = found.Items.Select(t => t.Id).ToArray();
        var holders = teamIds.Length == 0
            ? []
            : await context.Set<Registration>().AsNoTracking()
                .Where(r => r.EditionId == editionId && teamIds.Contains(r.TeamId)
                    && r.Status != RegistrationStatus.Withdrawn && r.Status != RegistrationStatus.Rejected)
                .ToDictionaryAsync(r => r.TeamId, r => new RegistrationHolderResponse(r.Id, r.Status), cancellationToken);
        return Result.Success(new EntrantCandidatesResponse(
            [.. found.Items.Select(t => new EntrantCandidateResponse(
                t.Id, t.Name, t.ShortName, t.Code, t.GenderCategory, t.AgeGroup, t.Level, t.Status, holders.GetValueOrDefault(t.Id)))],
            found.HasMore));
    }
}

internal static class EntrantCandidatesEndpoint
{
    public static void Map(IEndpointRouteBuilder editions) => editions
        .MapGet("/{editionId:guid}/entrant-candidates", HandleAsync)
        .WithName("ListEntrantCandidates")
        .WithSummary("Search teams to enter in an edition")
        .WithDescription(
            "The organisation's teams of the competition's sport that aren't archived, matching `q` (required, at most 100 " +
            "characters) as the Teams directory does, in its order: at most `limit` (1–50, default 20), with `hasMore`. Each " +
            "has its current name, category and status (suspended and disbanded teams can't be entered) and its registration " +
            "for the edition that isn't withdrawn or rejected (`registration`, null when none). An edition of another " +
            "competition is EDITION_NOT_FOUND.")
        .RequireAction(CompetitionsActions.RegistrationCandidates)
        .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
        .ValidateRequest<EntrantCandidatesRequest>(CommonErrors.InvalidQuery)
        .ProducesErrors(CommonErrors.InvalidQuery, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.EditionNotFound);

    private static async Task<Results<Ok<EntrantCandidatesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [AsParameters] EntrantCandidatesRequest request,
        EntrantCandidatesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, request.Q!, request.LimitOrDefault(), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : TypedResults.Ok(result.Value);
    }
}
