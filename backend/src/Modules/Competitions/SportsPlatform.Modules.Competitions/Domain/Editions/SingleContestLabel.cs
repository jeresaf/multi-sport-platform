using System.Globalization;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// The label a single-contest edition gets when none is sent (S10 D20): "Ntinda Swifts – Kisaasi Kestrels 2027-02-06". It
/// fits <see cref="EditionDetails.LabelMaxLength"/> by cutting the names, the longer one first, never the day.
/// </summary>
public static class SingleContestLabel
{
    private const string _between = " – ";

    public static string Of(string home, string away, DateOnly date)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        ArgumentException.ThrowIfNullOrWhiteSpace(away);
        var (first, second) = (home.Trim(), away.Trim());
        var day = " " + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var room = EditionDetails.LabelMaxLength - _between.Length - day.Length;
        var half = room / 2;
        var firstRoom = Math.Max(half, room - second.Length);
        var secondRoom = Math.Max(room - half, room - first.Length);
        return Cut(first, firstRoom) + _between + Cut(second, secondRoom) + day;
    }

    private static string Cut(string name, int length)
    {
        if (name.Length <= length)
        {
            return name;
        }

        // Never half of a character stored as two.
        var end = char.IsHighSurrogate(name[length - 1]) ? length - 1 : length;
        return name[..end].TrimEnd();
    }
}
