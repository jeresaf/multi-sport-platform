using System.Globalization;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.Modules.Competitions.Domain.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;

/// <summary>
/// <paramref name="Search"/> is the trimmed <c>q</c>; no status means every state but <c>ARCHIVED</c>;
/// <paramref name="After"/> is the sort key and ID of the previous page's last competition.
/// </summary>
public sealed record CompetitionsQuery(string? Search, string? Variant, CompetitionStatus? Status, int Limit, DirectoryCursor? After);

/// <summary>The directory's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListCompetitionsRequest(
    [FromQuery(Name = "q")] string? Q,
    [FromQuery(Name = "variant")] string? Variant,
    [FromQuery(Name = "status")] string? Status,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    public const int DefaultLimit = 25;
    public const int MaxLimit = 100;
    public const int SearchMaxLength = 100;

    private static readonly Dictionary<string, CompetitionStatus> _statuses = Enum.GetValues<CompetitionStatus>().ToDictionary(
        value => MessageSerialization.EnumNamingPolicy.ConvertName(value.ToString()), StringComparer.Ordinal);

    public static IReadOnlyCollection<string> Statuses => _statuses.Keys;

    public static bool TryParseStatus(string value, out CompetitionStatus status) => _statuses.TryGetValue(value, out status);

    public static bool TryParseLimit(string value, out int limit) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit is >= 1 and <= MaxLimit;

    public static bool TryParseCursor(string value, out DirectoryCursor cursor) =>
        DirectoryCursor.TryDecode(value, CompetitionDetails.NameMaxLength, out cursor);

    /// <summary>The query; call it only after the validator accepted the request.</summary>
    public CompetitionsQuery ToQuery()
    {
        CompetitionStatus? status = null;
        if (Status is not null)
        {
            status = TryParseStatus(Status, out var parsed) ? parsed : throw NotValidated();
        }

        var limit = DefaultLimit;
        if (Limit is not null && !TryParseLimit(Limit, out limit))
        {
            throw NotValidated();
        }

        DirectoryCursor? after = null;
        if (Cursor is not null)
        {
            after = TryParseCursor(Cursor, out var cursor) ? cursor : throw NotValidated();
        }

        return new CompetitionsQuery(
            string.IsNullOrWhiteSpace(Q) ? null : Q.Trim(), string.IsNullOrWhiteSpace(Variant) ? null : Variant.Trim(), status,
            limit, after);
    }

    private static InvalidOperationException NotValidated() => new("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListCompetitionsRequestValidator : AbstractValidator<ListCompetitionsRequest>
{
    public ListCompetitionsRequestValidator()
    {
        RuleFor(request => request.Q)
            .Must(q => q is null || q.Length <= ListCompetitionsRequest.SearchMaxLength)
            .WithMessage($"'q' is at most {ListCompetitionsRequest.SearchMaxLength} characters.")
            // PostgreSQL refuses a NUL in text, and no name holds a control character.
            .Must(q => q is null || !q.Any(char.IsControl))
            .WithMessage("'q' can't contain control characters.");
        RuleFor(request => request.Variant)
            .Must(variant => variant is null || (variant.Length <= CompetitionDetails.VariantMaxLength && !variant.Any(char.IsControl)))
            .WithMessage($"'variant' must be a sport variant code of at most {CompetitionDetails.VariantMaxLength} characters.");
        RuleFor(request => request.Status)
            .Must(status => status is null || ListCompetitionsRequest.TryParseStatus(status, out _))
            .WithMessage($"'status' must be one of: {string.Join(", ", ListCompetitionsRequest.Statuses)}.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListCompetitionsRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListCompetitionsRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || ListCompetitionsRequest.TryParseCursor(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");
    }
}
