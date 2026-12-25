using System.Buffers.Text;
using System.Globalization;
using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

/// <summary>The list's filters, combined with AND; <paramref name="After"/> is the previous page's last fixture.</summary>
public sealed record FixturesQuery(
    Guid? StageId, Guid? RoundId, FixturePublication? Publication, ContestStatus? Status, Guid? TeamId, int Limit, FixtureCursor? After);

/// <summary>The opaque cursor of the fixtures' order: stage, round, sequence and ID of a page's last fixture, base64url-encoded.</summary>
public sealed record FixtureCursor(int StagePosition, int RoundNumber, int Sequence, Guid Id)
{
    // Three whole numbers, a UUID and three separators, base64url-encoded.
    private const int _maxLength = 90;

    public string Encode() => Base64Url.EncodeToString(Encoding.ASCII.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"{StagePosition}.{RoundNumber}.{Sequence}.{Id:N}")));

    /// <summary>Decodes a cursor this list gave, encoded exactly as <see cref="Encode"/> does.</summary>
    public static bool TryDecode(string? text, out FixtureCursor cursor)
    {
        cursor = new FixtureCursor(0, 0, 0, Guid.Empty);
        if (string.IsNullOrEmpty(text) || text.Length > _maxLength || !Base64Url.IsValid(text))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(text)).Split('.');
        if (parts.Length != 4
            || !TryParse(parts[0], out var stage) || !TryParse(parts[1], out var round) || !TryParse(parts[2], out var sequence)
            || !Guid.TryParseExact(parts[3], "N", out var id))
        {
            return false;
        }

        cursor = new FixtureCursor(stage, round, sequence, id);
        return cursor.Encode() == text;

        static bool TryParse(string part, out int value) => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>The list's query parameters as sent (text, so every bad value is <c>VALIDATION_INVALID_QUERY</c>).</summary>
public sealed record ListFixturesRequest(
    [FromQuery(Name = "stageId")] string? StageId,
    [FromQuery(Name = "roundId")] string? RoundId,
    [FromQuery(Name = "publication")] string? Publication,
    [FromQuery(Name = "status")] string? Status,
    [FromQuery(Name = "teamId")] string? TeamId,
    [FromQuery(Name = "limit")] string? Limit,
    [FromQuery(Name = "cursor")] string? Cursor)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    private static readonly Dictionary<string, FixturePublication> _publications = ByName<FixturePublication>();
    private static readonly Dictionary<string, ContestStatus> _statuses = ByName<ContestStatus>();

    public static IReadOnlyCollection<string> Publications => _publications.Keys;

    public static IReadOnlyCollection<string> Statuses => _statuses.Keys;

    public static bool IsPublication(string value) => _publications.ContainsKey(value);

    public static bool IsStatus(string value) => _statuses.ContainsKey(value);

    public static bool TryParseId(string value, out Guid id) => Guid.TryParseExact(value, "D", out id);

    public static bool TryParseLimit(string value, out int limit) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit is >= 1 and <= MaxLimit;

    /// <summary>The query; call it only after the validator accepted the request.</summary>
    public FixturesQuery ToQuery()
    {
        var limit = DefaultLimit;
        if (Limit is not null && !TryParseLimit(Limit, out limit))
        {
            throw NotValidated();
        }

        FixtureCursor? after = null;
        if (Cursor is not null)
        {
            after = FixtureCursor.TryDecode(Cursor, out var cursor) ? cursor : throw NotValidated();
        }

        return new FixturesQuery(
            IdOf(StageId),
            IdOf(RoundId),
            Publication is null ? null : _publications[Publication],
            Status is null ? null : _statuses[Status],
            IdOf(TeamId),
            limit,
            after);
    }

    private static Guid? IdOf(string? value) => value is null ? null : TryParseId(value, out var id) ? id : throw NotValidated();

    private static Dictionary<string, TEnum> ByName<TEnum>()
        where TEnum : struct, Enum =>
        Enum.GetValues<TEnum>().ToDictionary(
            value => MessageSerialization.EnumNamingPolicy.ConvertName(value.ToString()), StringComparer.Ordinal);

    private static InvalidOperationException NotValidated() => new("Validate the request first.");
}

/// <summary>Messages name the parameter and the accepted values, never echo what was sent.</summary>
public sealed class ListFixturesRequestValidator : AbstractValidator<ListFixturesRequest>
{
    public ListFixturesRequestValidator()
    {
        RuleFor(request => request.StageId).Must(BeIdOrNull).WithMessage("'stageId' must be a UUID.");
        RuleFor(request => request.RoundId).Must(BeIdOrNull).WithMessage("'roundId' must be a UUID.");
        RuleFor(request => request.TeamId).Must(BeIdOrNull).WithMessage("'teamId' must be a UUID.");
        RuleFor(request => request.Publication)
            .Must(publication => publication is null || ListFixturesRequest.IsPublication(publication))
            .WithMessage($"'publication' must be one of: {string.Join(", ", ListFixturesRequest.Publications)}.");
        RuleFor(request => request.Status)
            .Must(status => status is null || ListFixturesRequest.IsStatus(status))
            .WithMessage($"'status' must be one of: {string.Join(", ", ListFixturesRequest.Statuses)}.");
        RuleFor(request => request.Limit)
            .Must(limit => limit is null || ListFixturesRequest.TryParseLimit(limit, out _))
            .WithMessage($"'limit' must be a whole number between 1 and {ListFixturesRequest.MaxLimit}.");
        RuleFor(request => request.Cursor)
            .Must(cursor => cursor is null || FixtureCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be a nextCursor returned by this list.");
    }

    private static bool BeIdOrNull(string? value) => value is null || ListFixturesRequest.TryParseId(value, out _);
}
