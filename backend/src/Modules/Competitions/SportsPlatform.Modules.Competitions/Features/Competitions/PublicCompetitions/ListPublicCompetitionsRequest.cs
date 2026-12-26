using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.PublicCompetitions;

/// <summary>The public list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListPublicCompetitionsRequest(
    [FromQuery(Name = "variant")] string? Variant,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    /// <summary>The query, parsed as the admin directory's; call it only after the validator accepted the request.</summary>
    public CompetitionsQuery ToQuery() => new ListCompetitionsRequest(Q: null, Variant, Status: null, Limit, Cursor).ToQuery();
}

/// <summary>The admin directory's rules. Messages never echo what was sent.</summary>
public sealed class ListPublicCompetitionsRequestValidator : AbstractValidator<ListPublicCompetitionsRequest>
{
    public ListPublicCompetitionsRequestValidator()
    {
        RuleFor(request => request.Variant)
            .Must(variant => variant is null || (variant.Length <= CompetitionDetails.VariantMaxLength && !variant.Any(char.IsControl)))
            .WithMessage($"'variant' must be a sport variant code of at most {CompetitionDetails.VariantMaxLength} characters.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListCompetitionsRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListCompetitionsRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || ListCompetitionsRequest.TryParseCursor(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");
    }
}
