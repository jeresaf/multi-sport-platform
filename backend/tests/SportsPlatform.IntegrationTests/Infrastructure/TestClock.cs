using Microsoft.Extensions.Time.Testing;

namespace SportsPlatform.IntegrationTests.Infrastructure;

/// <summary>
/// The test app's clock: a <see cref="FakeTimeProvider"/> that <see cref="DatabaseTest"/> puts back to
/// <see cref="Start"/> before each test (S07 carry-over), so a test's dates don't depend on the tests that ran before it.
/// A fake clock can't go back, so a reset swaps in a new one; a timer made before the reset stays on the old clock.
/// </summary>
public sealed class TestClock : TimeProvider
{
    /// <summary>Where every test starts: 2026-10-17 09:00 UTC (12:00 in Kampala).</summary>
    public static readonly DateTimeOffset Start = new(2026, 10, 17, 9, 0, 0, TimeSpan.Zero);

    private FakeTimeProvider _inner = new(Start);

    public override long TimestampFrequency => _inner.TimestampFrequency;

    public override TimeZoneInfo LocalTimeZone => _inner.LocalTimeZone;

    public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow();

    public override long GetTimestamp() => _inner.GetTimestamp();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        _inner.CreateTimer(callback, state, dueTime, period);

    public void Advance(TimeSpan delta) => _inner.Advance(delta);

    public void SetUtcNow(DateTimeOffset value) => _inner.SetUtcNow(value);

    public void Reset() => _inner = new FakeTimeProvider(Start);
}
