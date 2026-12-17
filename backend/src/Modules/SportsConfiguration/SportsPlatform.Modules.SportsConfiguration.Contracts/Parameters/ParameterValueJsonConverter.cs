using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

/// <summary>
/// A <see cref="ParameterValue"/> as its bare JSON value: a whole number, <c>true</c>/<c>false</c>, a string, an array of
/// strings, or <c>null</c> (<see cref="ParameterValue.Null"/>). A string that is an ISO day (<c>2027-01-01</c>) is a
/// day; any other string is a choice (codes are upper snake case, so the two never meet).
/// </summary>
public sealed class ParameterValueJsonConverter : JsonConverter<ParameterValue>
{
    /// <summary>How a day is written: an ISO date.</summary>
    public const string DateFormat = "yyyy-MM-dd";

    private const string _expected = "A parameter value is a whole number, true or false, a code, a list of codes, a day or null.";

    /// <summary>JSON <c>null</c> is <see cref="ParameterValue.Null"/>, not a missing value.</summary>
    public override bool HandleNull => true;

    public override ParameterValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => ParameterValue.Null,
        JsonTokenType.Number when reader.TryGetInt32(out var number) => ParameterValue.Of(number),
        JsonTokenType.True or JsonTokenType.False => ParameterValue.Of(reader.GetBoolean()),
        JsonTokenType.String when TryReadDate(reader.GetString(), out var date) => ParameterValue.Of(date),
        JsonTokenType.String when !string.IsNullOrWhiteSpace(reader.GetString()) => ParameterValue.Of(reader.GetString()!),
        JsonTokenType.StartArray => ParameterValue.Of(ReadItems(ref reader)),
        _ => throw new JsonException(_expected),
    };

    public override void Write(Utf8JsonWriter writer, ParameterValue value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null || value.IsNull)
        {
            writer.WriteNullValue();
            return;
        }

        switch (value.Type)
        {
            case ParameterType.Number:
                writer.WriteNumberValue(value.Number);
                break;
            case ParameterType.Flag:
                writer.WriteBooleanValue(value.Flag);
                break;
            case ParameterType.Choice:
                writer.WriteStringValue(value.Choice);
                break;
            case ParameterType.List:
                writer.WriteStartArray();
                foreach (var item in value.Items)
                {
                    writer.WriteStringValue(item);
                }

                writer.WriteEndArray();
                break;
            case ParameterType.Date:
                writer.WriteStringValue(value.ToString());
                break;
            default:
                throw new InvalidOperationException($"Unknown parameter type {value.Type}.");
        }
    }

    /// <summary>Whether <paramref name="text"/> is a day written exactly as <see cref="DateFormat"/>.</summary>
    public static bool TryReadDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static List<string> ReadItems(ref Utf8JsonReader reader)
    {
        var items = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.String || string.IsNullOrWhiteSpace(reader.GetString()))
            {
                throw new JsonException(_expected);
            }

            items.Add(reader.GetString()!);
        }

        return items;
    }
}
