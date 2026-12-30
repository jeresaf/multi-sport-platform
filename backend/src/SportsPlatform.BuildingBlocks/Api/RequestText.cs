using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace SportsPlatform.BuildingBlocks.Api;

/// <summary>
/// The characters no text sent to the API may have, whatever the field: control characters other than a tab and line
/// breaks, half of a surrogate pair, and the code points Unicode keeps for internal use (U+FFFE). PostgreSQL stores no NUL
/// and .NET normalises none of the others, so a field that let one through answered 500. Checked for every validated
/// request (<see cref="RequestValidationExtensions"/>); such text is refused, never changed.
/// </summary>
public static class RequestText
{
    // How deep a request's members are looked at: deeper than any request nests.
    private const int _maxDepth = 12;

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _members = new();

    /// <summary>Whether <paramref name="text"/> has none of the refused characters.</summary>
    public static bool IsAllowed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (var i = 0; i < text.Length;)
        {
            // False for half of a surrogate pair: no rune starts here.
            if (!Rune.TryGetRuneAt(text, i, out var rune) || IsRefused(rune))
            {
                return false;
            }

            i += rune.Utf16SequenceLength;
        }

        return true;
    }

    /// <summary><paramref name="text"/> without the refused characters, for text that is kept whatever it holds (an audit reason).</summary>
    public static string Strip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (IsAllowed(text))
        {
            return text;
        }

        var kept = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            if (!Rune.TryGetRuneAt(text, i, out var rune))
            {
                i++;
                continue;
            }

            if (!IsRefused(rune))
            {
                kept.Append(rune.ToString());
            }

            i += rune.Utf16SequenceLength;
        }

        return kept.ToString();
    }

    /// <summary>
    /// The paths of <paramref name="request"/>'s members, at any depth, whose text has refused characters, as a validator
    /// names them (<c>ExternalIdentifiers[0].Value</c>).
    /// </summary>
    public static IReadOnlyList<string> RefusedFields(object request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var refused = new List<string>();
        Look(request, string.Empty, 0, refused);
        return refused;
    }

    /// <summary>
    /// Whether every name and text of <paramref name="json"/> can be read: JSON may escape half of a surrogate pair
    /// (<c>"\ud800"</c>), which .NET refuses only once the value is read.
    /// </summary>
    public static bool IsReadable(JsonElement json)
    {
        try
        {
            switch (json.ValueKind)
            {
                case JsonValueKind.String:
                    _ = json.GetString();
                    return true;
                case JsonValueKind.Array:
                    return json.EnumerateArray().All(IsReadable);
                case JsonValueKind.Object:
                    return json.EnumerateObject().All(property => property.Name is not null && IsReadable(property.Value));
                default:
                    return true;
            }
        }
        catch (InvalidOperationException)
        {
            // What the reader throws for text that isn't Unicode; the kinds are checked above, so nothing else does.
            return false;
        }
    }

    private static bool IsRefused(Rune rune) =>
        (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control && rune.Value is not ('\t' or '\n' or '\r'))
        || rune.Value is >= 0xFDD0 and <= 0xFDEF
        || (rune.Value & 0xFFFE) == 0xFFFE;

    private static void Look(object? value, string path, int depth, List<string> refused)
    {
        if (value is null || depth > _maxDepth)
        {
            return;
        }

        switch (value)
        {
            case string text:
                if (!IsAllowed(text))
                {
                    refused.Add(path);
                }

                break;
            case JsonElement json:
                LookAt(json, path, depth, refused);
                break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    var key = entry.Key as string;
                    if (key is not null && !IsAllowed(key))
                    {
                        // The name itself can't be answered: the field that holds it is.
                        refused.Add(path);
                        continue;
                    }

                    Look(entry.Value, key is null ? path : Join(path, key), depth + 1, refused);
                }

                break;
            case IEnumerable items:
                var index = 0;
                foreach (var item in items)
                {
                    Look(item, $"{path}[{index++}]", depth + 1, refused);
                }

                break;
            default:
                if (IsRequestType(value.GetType()))
                {
                    foreach (var member in _members.GetOrAdd(value.GetType(), MembersOf))
                    {
                        Look(member.GetValue(value), Join(path, member.Name), depth + 1, refused);
                    }
                }

                break;
        }
    }

    private static void LookAt(JsonElement json, string path, int depth, List<string> refused)
    {
        if (!IsReadable(json))
        {
            refused.Add(path);
            return;
        }

        switch (json.ValueKind)
        {
            case JsonValueKind.String:
                Look(json.GetString(), path, depth, refused);
                break;
            case JsonValueKind.Array:
                Look(json.EnumerateArray().Cast<object>().ToList(), path, depth, refused);
                break;
            case JsonValueKind.Object:
                foreach (var property in json.EnumerateObject())
                {
                    if (!IsAllowed(property.Name))
                    {
                        refused.Add(path);
                        continue;
                    }

                    Look(property.Value, Join(path, property.Name), depth + 1, refused);
                }

                break;
        }
    }

    private static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";

    // Ours, not an enum's or a value's: a date or an ID holds no text.
    private static bool IsRequestType(Type type) =>
        !type.IsEnum && type.Namespace?.StartsWith("SportsPlatform", StringComparison.Ordinal) == true;

    private static PropertyInfo[] MembersOf(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanRead && property.GetIndexParameters().Length == 0 && MayHoldText(property.PropertyType)),
    ];

    private static bool MayHoldText(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(string) || type == typeof(object) || type == typeof(JsonElement)
            || typeof(IEnumerable).IsAssignableFrom(type) || IsRequestType(type);
    }
}
