using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary>A side not known yet, in the words the apps use (<c>slotWords</c> in web/packages/ui/src/lib/words.ts).</summary>
public static class SlotWords
{
    /// <summary><c>WINNER_OF</c> and <c>SEMI_FINALS_1</c> → "Winner of Semi finals, pairing 1".</summary>
    public static string Of(ParticipantKind kind, string? pairingCode) => (kind, pairingCode) switch
    {
        (ParticipantKind.WinnerOf, { } code) => $"Winner of {PairingOf(code)}",
        (ParticipantKind.LoserOf, { } code) => $"Loser of {PairingOf(code)}",
        _ => "To be confirmed",
    };

    private static string PairingOf(string code)
    {
        var last = code.LastIndexOf('_');
        return last > 0 && last < code.Length - 1 && code[(last + 1)..].All(char.IsAsciiDigit)
            ? $"{Humanize(code[..last])}, pairing {code[(last + 1)..]}"
            : Humanize(code);
    }

    private static string Humanize(string code)
    {
        var words = string.Join(' ', code.Split('_', StringSplitOptions.RemoveEmptyEntries));
        return words.Length == 0 ? words : string.Concat(words[..1].ToUpperInvariant(), words[1..].ToLowerInvariant());
    }
}
