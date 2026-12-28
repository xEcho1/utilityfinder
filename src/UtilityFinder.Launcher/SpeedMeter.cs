using System.Diagnostics;

namespace UtilityFinder.Launcher;

/// <summary>Download speed over a sliding window, and a time-left estimate.</summary>
public sealed class SpeedMeter
{
    private readonly Queue<(double t, long bytes)> _samples = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long? _lastTotal;
    private string? _lastKey;

    public double? BytesPerSecond { get; private set; }

    public void Reset()
    {
        _samples.Clear();
        BytesPerSecond = null;
        _lastTotal = null;
    }

    /// <summary>Add a sample. A new step, a different total or a counter going backwards starts over.</summary>
    public void Add(string key, long done, long? total)
    {
        if (key != _lastKey || total != _lastTotal || (_samples.Count > 0 && done < _samples.Last().bytes))
        {
            Reset();
            _lastKey = key;
            _lastTotal = total;
        }
        double now = _clock.Elapsed.TotalSeconds;
        _samples.Enqueue((now, done));
        while (_samples.Count > 2 && now - _samples.Peek().t > 8) _samples.Dequeue();
        var first = _samples.Peek();
        double dt = now - first.t;
        BytesPerSecond = dt >= 1 ? (done - first.bytes) / dt : BytesPerSecond;
    }

    public TimeSpan? TimeLeft(long done, long? total)
        => total is > 0 && BytesPerSecond is > 1 ? TimeSpan.FromSeconds((total.Value - done) / BytesPerSecond.Value) : null;

    public static string Size(double bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (1L << 10):0} KB",
        _ => $"{bytes:0} B",
    };

    public static string Duration(TimeSpan t) => t.TotalSeconds switch
    {
        < 60 => "less than a minute left",
        < 3600 => $"about {Math.Ceiling(t.TotalMinutes):0} min left",
        _ => $"about {(int)t.TotalHours} h {t.Minutes:00} min left",
    };
}
