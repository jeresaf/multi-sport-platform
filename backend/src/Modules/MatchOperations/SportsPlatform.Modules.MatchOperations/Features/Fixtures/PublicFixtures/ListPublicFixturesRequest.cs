using System.Buffers.Text;
using System.Globalization;
using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;

/// <summary>
/// What the public list is asked for: a day (<paramref name="Date"/>, null for the tenant's today) when neither
/// <paramref name="EditionId"/> nor <paramref name="TeamId"/> is given, else a page of theirs.
/// </summary>
public sealed record PublicFixturesQuery(
    DateOnly? Date, Guid? EditionId, Guid? TeamId, DateOnly? From, DateOnly? To, string? Variant, int Limit, PublicFixtureCursor? After)
{
    public bool IsByDay => EditionId is null && TeamId is null;
}

/// <summary>The opaque cursor of the public order: day, last start and ID of a page's last fixture, all public, base64url-encoded.</summary>
public sealed record PublicFixtureCursor(DateOnly Day, DateTimeOffset Start, Guid Id)
{
    // A day number, the start's ticks, a UUID and two separators, base64url-encoded.
    private const int _maxLength = 88;

    public string Encode() => Base64Url.EncodeToString(Encoding.ASCII.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"{Day.DayNumber}.{Start.UtcTicks}.{Id:N}")));

    /// <summary>Decodes a cursor this list gave, encoded exactly as <see cref="Encode"/> does.</summary>
    public static bool TryDecode(string? text, out PublicFixtureCursor cursor)
    {
        cursor = new PublicFixtureCursor(DateOnly.MinValue, DateTimeOffset.MinValue, Guid.Empty);
        if (string.IsNullOrEmpty(text) || text.Length > _maxLength || !Base64Url.IsValid(text))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(text)).Split('.');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day > DateOnly.MaxValue.DayNumber
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(parts[2], "N", out var id))
        {
            return false;
        }

        cursor = new PublicFixtureCursor(DateOnly.FromDayNumber(day), new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return cursor.Encode() == text;
    }
}

/// <summary>The public list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListPublicFixturesRequest(
    [FromQuery(Name = "date")] string? Date,
    [FromQuery(Name = "editionId")] string? EditionId,
    [FromQuery(Name = "teamId")] string? TeamId,
    [FromQuery(Name = "from")] string? From,
    [FromQuery(Name = "to")] string? To,
    [FromQuery(Name = "variant")] string? Variant,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    /// <summary>The query; call it only after the validator accepted the request.</summary>
    public PublicFixturesQuery ToQuery()
    {
        var limit = ListFixturesRequest.DefaultLimit;
        if (Limit is not null && !ListFixturesRequest.TryParseLimit(Limit, out limit))
        {
            throw NotValidated();
        }

        PublicFixtureCursor? after = null;
        if (Cursor is not null)
        {
            after = PublicFixtureCursor.TryDecode(Cursor, out var cursor) ? cursor : throw NotValidated();
        }

        return new PublicFixturesQuery(DateOf(Date), IdOf(EditionId), IdOf(TeamId), DateOf(From), DateOf(To), Variant, limit, after);
    }

    private static Guid? IdOf(string? value) =>
        value is null ? null : ListFixturesRequest.TryParseId(value, out var id) ? id : throw NotValidated();

    private static DateOnly? DateOf(string? value) =>
        value is null ? null : ListFixturesRequest.TryParseDate(value, out var date) ? date : throw NotValidated();

    private static InvalidOperationException NotValidated() => new("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListPublicFixturesRequestValidator : AbstractValidator<ListPublicFixturesRequest>
{
    private const string _byEditionOrTeam = "needs 'editionId' or 'teamId'; a day is read whole.";

    public ListPublicFixturesRequestValidator()
    {
        RuleFor(request => request.Date).Must(BeDateOrNull).WithMessage("'date' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.Date)
            .Must((request, date) => date is null || IsByDay(request))
            .WithMessage("'date' can't be combined with 'editionId' or 'teamId'; send 'from' and 'to'.");
        RuleFor(request => request.EditionId).Must(BeIdOrNull).WithMessage("'editionId' must be a UUID.");
        RuleFor(request => request.TeamId).Must(BeIdOrNull).WithMessage("'teamId' must be a UUID.");
        RuleFor(request => request.From).Must(BeDateOrNull).WithMessage("'from' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To).Must(BeDateOrNull).WithMessage("'to' must be a date (YYYY-MM-DD).");
        RuleFor(request => request.To)
            .Must((request, value) =>
                request.From is null || value is null
                || !ListFixturesRequest.TryParseDate(request.From, out var from) || !ListFixturesRequest.TryParseDate(value, out var to)
                || from <= to)
            .WithMessage("'to' must not be before 'from'.");
        RuleFor(request => request.Variant)
            .Must(variant => variant is null || (variant.Length <= Contest.CodeMaxLength && !variant.Any(char.IsControl)))
            .WithMessage($"'variant' must be a sport variant code of at most {Contest.CodeMaxLength} characters.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListFixturesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListFixturesRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || PublicFixtureCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");

        When(IsByDay, () =>
        {
            RuleFor(request => request.From).Null().WithMessage($"'from' {_byEditionOrTeam}");
            RuleFor(request => request.To).Null().WithMessage($"'to' {_byEditionOrTeam}");
            RuleFor(request => request.Limit).Null().WithMessage($"'limit' {_byEditionOrTeam}");
            RuleFor(request => request.Cursor).Null().WithMessage($"'cursor' {_byEditionOrTeam}");
        });
    }

    private static bool IsByDay(ListPublicFixturesRequest request) => request.EditionId is null && request.TeamId is null;

    private static bool BeDateOrNull(string? value) => value is null || ListFixturesRequest.TryParseDate(value, out _);

    private static bool BeIdOrNull(string? value) => value is null || ListFixturesRequest.TryParseId(value, out _);
}
