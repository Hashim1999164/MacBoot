using MacBoot.Core;

namespace MacBoot.UI;

/// <summary>A page that shows how much time has passed. The window calls this every second.</summary>
internal interface ITimed
{
    void Tick();
}

/// <summary>How long something has taken, and how long the rest will take. The second one is only there when it can be measured.</summary>
internal sealed class Times(TimeProvider clock)
{
    private readonly Pace _pace = new(clock);
    private TimeSpan _before;
    private long? _start;
    private long _total;

    public double? BytesPerSecond => _start is null ? null : _pace.BytesPerSecond;

    /// <summary>Starts to count, or goes on after a pause.</summary>
    public void Start()
    {
        _start ??= clock.GetTimestamp();
        Restart();
    }

    public void Pause() => (_before, _start) = (Passed, null);

    /// <summary>What follows has a speed of its own.</summary>
    public void Restart()
    {
        _pace.Restart();
        _total = 0;
    }

    public void Add(long done, long total)
    {
        _total = total;
        if (total > 0)
        {
            _pace.Add(done);
        }
    }

    private TimeSpan Passed => _before + (_start is { } start ? clock.GetElapsedTime(start) : TimeSpan.Zero);

    /// <summary>For example "4:12 elapsed · about 3 minutes left". Empty before it has started.</summary>
    /// <param name="scope">What the rest is about, for example " in this step".</param>
    public string Describe(string scope = "") =>
        _start is null && _before == TimeSpan.Zero ? string.Empty
        : _start is not null && _total > 0 && _pace.Remaining(_total) is { } rest ? $"{Duration.Format(Passed)} elapsed · {Duration.Left(rest)}{scope}"
        : $"{Duration.Format(Passed)} elapsed";
}
