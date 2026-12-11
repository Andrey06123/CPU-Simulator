namespace CpuSimulator.UI;

/// <summary>
/// Remembers when values changed so panels can briefly highlight them with a fading color.
/// </summary>
public sealed class FlashTracker<TKey> where TKey : notnull
{
    private readonly Dictionary<TKey, DateTime> _marks = new();

    /// <summary>How long a highlight lasts.</summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromMilliseconds(1400);

    /// <summary>True while at least one highlight is still fading.</summary>
    public bool IsActive
    {
        get
        {
            Prune();
            return _marks.Count > 0;
        }
    }

    public void Mark(TKey key) => _marks[key] = DateTime.Now;

    public void Clear() => _marks.Clear();

    /// <summary>Highlight strength in [0, 1]: 1 right after the change, fading to 0.</summary>
    public float Intensity(TKey key)
    {
        if (!_marks.TryGetValue(key, out var at)) return 0f;
        double t = (DateTime.Now - at).TotalMilliseconds / Duration.TotalMilliseconds;
        return t >= 1 ? 0f : (float)(1 - t * t);
    }

    private void Prune()
    {
        var now = DateTime.Now;
        foreach (var key in _marks.Where(kv => now - kv.Value > Duration).Select(kv => kv.Key).ToList())
            _marks.Remove(key);
    }
}
