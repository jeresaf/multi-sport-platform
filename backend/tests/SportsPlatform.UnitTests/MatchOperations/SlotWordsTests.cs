using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A side not known yet reads as in the apps (web/packages/ui/src/lib/words.ts).</summary>
public sealed class SlotWordsTests
{
    [Theory]
    [InlineData(ParticipantKind.WinnerOf, "SEMI_FINALS_1", "Winner of Semi finals, pairing 1")]
    [InlineData(ParticipantKind.LoserOf, "ROUND_3_12", "Loser of Round 3, pairing 12")]
    [InlineData(ParticipantKind.WinnerOf, "FINAL", "Winner of Final")]
    [InlineData(ParticipantKind.Entrant, null, "To be confirmed")]
    public void A_slot_is_named_by_its_pairing(ParticipantKind kind, string? code, string words) =>
        SlotWords.Of(kind, code).ShouldBe(words);
}
