using System.Globalization;
using System.Text.Json.Serialization;

namespace SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;

/// <summary>
/// The value of a typed parameter (a format's or a ruleset template's): a whole number, a flag, a choice, an ordered list
/// of codes, a day, or <see cref="Null"/> for a nullable parameter left empty. Its JSON is the bare value, <c>2</c>,
/// <c>true</c>, <c>"RANDOM"</c>, <c>["POINTS", "WINS"]</c>, <c>"2027-01-01"</c> or <c>null</c>
/// (<see cref="ParameterValueJsonConverter"/>). Two values are equal when their type and value are (a list's items in
/// order).
/// </summary>
[JsonConverter(typeof(ParameterValueJsonConverter))]
public sealed record ParameterValue
{
    /// <summary>The empty value of a nullable parameter (S09 D12): no limit, no day.</summary>
    public static ParameterValue Null { get; } = new(null, 0, false, null, [], null);

    private ParameterValue(ParameterType? type, int number, bool flag, string? choice, IReadOnlyList<string> items, DateOnly? date)
    {
        Type = type;
        Number = number;
        Flag = flag;
        Choice = choice;
        Items = items;
        Date = date;
    }

    /// <summary>The value's type; null for <see cref="Null"/>, which fits any nullable parameter.</summary>
    public ParameterType? Type { get; }

    /// <summary>Whether this is <see cref="Null"/>.</summary>
    public bool IsNull => Type is null;

    /// <summary>A number's value; 0 for other types.</summary>
    public int Number { get; }

    /// <summary>A flag's value; false for other types.</summary>
    public bool Flag { get; }

    /// <summary>A choice's value; null for other types.</summary>
    public string? Choice { get; }

    /// <summary>A list's codes in order; empty for other types.</summary>
    public IReadOnlyList<string> Items { get; }

    /// <summary>A day's value; null for other types.</summary>
    public DateOnly? Date { get; }

    public static ParameterValue Of(int number) => new(ParameterType.Number, number, false, null, [], null);

    public static ParameterValue Of(bool flag) => new(ParameterType.Flag, 0, flag, null, [], null);

    public static ParameterValue Of(string choice)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(choice);
        return new(ParameterType.Choice, 0, false, choice, [], null);
    }

    /// <summary>A list of codes, in the order given; an item may not be blank (repeats are the parameter's to refuse).</summary>
    public static ParameterValue Of(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        string[] list = [.. items];
        foreach (var item in list)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(item, nameof(items));
        }

        return new(ParameterType.List, 0, false, null, list, null);
    }

    public static ParameterValue Of(DateOnly date) => new(ParameterType.Date, 0, false, null, [], date);

    public bool Equals(ParameterValue? other) =>
        other is not null
        && Type == other.Type
        && Number == other.Number
        && Flag == other.Flag
        && string.Equals(Choice, other.Choice, StringComparison.Ordinal)
        && Items.SequenceEqual(other.Items, StringComparer.Ordinal)
        && Date == other.Date;

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Type);
        hash.Add(Number);
        hash.Add(Flag);
        hash.Add(Choice, StringComparer.Ordinal);
        foreach (var item in Items)
        {
            hash.Add(item, StringComparer.Ordinal);
        }

        hash.Add(Date);
        return hash.ToHashCode();
    }

    /// <summary>The value as its JSON reads, without quotes: <c>2</c>, <c>true</c>, <c>RANDOM</c>, <c>[POINTS, WINS]</c>, <c>2027-01-01</c>, <c>null</c>.</summary>
    public override string ToString() => Type switch
    {
        null => "null",
        ParameterType.Number => Number.ToString(CultureInfo.InvariantCulture),
        ParameterType.Flag => Flag ? "true" : "false",
        ParameterType.List => $"[{string.Join(", ", Items)}]",
        ParameterType.Date => Date!.Value.ToString(ParameterValueJsonConverter.DateFormat, CultureInfo.InvariantCulture),
        _ => Choice!,
    };
}
