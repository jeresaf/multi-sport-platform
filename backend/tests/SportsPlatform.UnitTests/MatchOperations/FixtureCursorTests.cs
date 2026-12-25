using System.Buffers.Text;
using System.Text;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>The fixtures list's cursor (S10 D19): it reads back what it wrote and refuses anything else.</summary>
public sealed class FixtureCursorTests
{
    [Theory]
    [InlineData(1, 1, 1, null)]
    [InlineData(1, 1, 1, 639_000_000_000_000_010L)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, 3_155_378_975_999_999_999L)]
    public void A_cursor_reads_back(int stage, int round, int sequence, long? startTicks)
    {
        var startsAt = startTicks is { } ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : (DateTimeOffset?)null;
        var cursor = new FixtureCursor(stage, round, startsAt, sequence, Guid.CreateVersion7());

        FixtureCursor.TryDecode(cursor.Encode(), out var read).ShouldBeTrue();
        read.ShouldBe(cursor);
    }

    [Theory]
    [InlineData("1.1.1.0198c0de00007000800000000000abcd")]
    [InlineData("1.1.-.1.not-an-id")]
    [InlineData("01.1.-.1.0198c0de00007000800000000000abcd")]
    [InlineData("-1.1.-.1.0198c0de00007000800000000000abcd")]
    [InlineData("99999999999.1.-.1.0198c0de00007000800000000000abcd")]
    [InlineData("1.1.-.1.0198C0DE00007000800000000000ABCD")]
    [InlineData("1.1..1.0198c0de00007000800000000000abcd")]
    [InlineData("1.1.-5.1.0198c0de00007000800000000000abcd")]
    [InlineData("1.1.3155378976000000000.1.0198c0de00007000800000000000abcd")]
    [InlineData("1.1.05.1.0198c0de00007000800000000000abcd")]
    public void Text_this_list_never_gave_is_refused(string text) =>
        FixtureCursor.TryDecode(Base64Url.EncodeToString(Encoding.ASCII.GetBytes(text)), out _).ShouldBeFalse();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    public void Text_that_isn_t_encoded_is_refused(string? text) => FixtureCursor.TryDecode(text, out _).ShouldBeFalse();
}
