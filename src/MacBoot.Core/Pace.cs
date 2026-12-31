namespace MacBoot.Core;

/// <summary>
/// Works out how fast something goes and how long the rest takes, from nothing but the bytes that were really handled in the
/// last seconds. While there's too little to go by, it says that it doesn't know.
/// </summary>
public sealed class Pace(TimeProvider clock)
{
    private static readonly TimeSpan Span = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Least = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(250);
    private readonly Queue<(long Time, long Done)> _samples = new();
    private (long Time, long Done) _last;

    /// <summary>Null while nobody knows, also when nothing has moved for a while.</summary>
    public double? BytesPerSecond
    {
        get
        {
            Forget();
            if (_samples.Count == 0 || clock.GetElapsedTime(_samples.Peek().Time) is var time && time < Least)
            {
                return null;
            }

            var speed = (_last.Done - _samples.Peek().Done) / time.TotalSeconds;
            return speed > 0 ? speed : null;
        }
    }

    public void Restart() => _samples.Clear();

    /// <param name="done">All bytes so far, not only the new ones.</param>
    public void Add(long done)
    {
        if (_samples.Count > 0 && done < _last.Done)
        {
            // Something has to be done again, so what was measured says nothing any more.
            Restart();
        }

        if (_samples.Count == 0 || clock.GetElapsedTime(_last.Time) >= Gap)
        {
            _last = (clock.GetTimestamp(), done);
            _samples.Enqueue(_last);
        }
    }

    public TimeSpan? Remaining(long total) =>
        BytesPerSecond is { } speed && (total - _last.Done) / speed is var seconds && seconds < TimeSpan.FromDays(9).TotalSeconds ? TimeSpan.FromSeconds(Math.Max(0, seconds)) : null;

    private void Forget()
    {
        while (_samples.Count > 1 && clock.GetElapsedTime(_samples.Peek().Time) > Span)
        {
            _samples.Dequeue();
        }
    }
}
