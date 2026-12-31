using MacBoot.Core;

namespace MacBoot.Core.Tests;

public class PaceTests
{
    private readonly Clock _clock = new();

    [Fact]
    public void Nothing_is_said_before_there_is_enough_to_go_by()
    {
        var pace = new Pace(_clock);
        Assert.Null(pace.Remaining(100));
        pace.Add(0);
        _clock.Pass(2.9);
        pace.Add(1000);
        Assert.Null(pace.BytesPerSecond);
        Assert.Null(pace.Remaining(10_000));
        _clock.Pass(0.6);
        pace.Add(3500);
        Assert.Equal(1000, pace.BytesPerSecond!.Value, 1);
        Assert.Equal(6.5, pace.Remaining(10_000)!.Value.TotalSeconds, 1);
    }

    [Fact]
    public void Only_the_last_seconds_count()
    {
        var pace = new Pace(_clock);
        long done = 0;
        for (var second = 0; second < 100; second++)
        {
            pace.Add(done);
            _clock.Pass(1);
            done += second < 50 ? 1_000_000 : 100;
        }

        Assert.InRange(pace.BytesPerSecond!.Value, 80, 101);
    }

    [Fact]
    public void When_nothing_moves_the_time_is_unknown_again()
    {
        var pace = new Pace(_clock);
        pace.Add(0);
        _clock.Pass(5);
        pace.Add(5000);
        Assert.NotNull(pace.Remaining(10_000));
        _clock.Pass(60);
        Assert.Null(pace.Remaining(10_000));
        Assert.Null(pace.BytesPerSecond);
    }

    [Fact]
    public void Starting_again_forgets_the_old_speed()
    {
        var pace = new Pace(_clock);
        pace.Add(0);
        _clock.Pass(5);
        pace.Add(5000);
        pace.Add(10);
        Assert.Null(pace.BytesPerSecond);
    }

    [Theory]
    [InlineData(0, "0:00", "less than a minute left")]
    [InlineData(59.9, "0:59", "less than a minute left")]
    [InlineData(61, "1:01", "about 1 minute left")]
    [InlineData(252, "4:12", "about 4 minutes left")]
    [InlineData(3852, "1:04:12", "about 64 minutes left")]
    [InlineData(6000, "1:40:00", "about 1 h 40 min left")]
    [InlineData(100_000, "27:46:40", "about 27 h 47 min left")]
    public void Times_are_short(double seconds, string passed, string left)
    {
        Assert.Equal(passed, Duration.Format(TimeSpan.FromSeconds(seconds)));
        Assert.Equal(left, Duration.Left(TimeSpan.FromSeconds(seconds)));
    }

    private sealed class Clock : TimeProvider
    {
        private long _now = 1;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => _now;

        public void Pass(double seconds) => _now += (long)Math.Round(seconds * 1000);
    }
}
