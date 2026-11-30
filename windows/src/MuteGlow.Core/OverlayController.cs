namespace MuteGlow.Core;

/// <summary>One drawn glow. A surface is a click-through, non-activating window in the real app.</summary>
public interface IGlowSurface : IDisposable
{
    /// <summary>Moves, resizes and (when needed) redraws the glow.</summary>
    void Update(GlowLayout layout);
}

public interface IGlowSurfaceFactory
{
    IGlowSurface Create(GlowLayout layout);
}

/// <summary>
/// Owns the glows currently on screen, one per muted call window. Call from the UI thread only.
/// It decides which glows exist, where they sit and when they go away; the surface does the drawing.
/// </summary>
public sealed class OverlayController
{
    private sealed class Entry(IGlowSurface surface, GlowLayout layout, string? badge)
    {
        public IGlowSurface Surface { get; } = surface;
        public GlowLayout Layout { get; set; } = layout;
        public string? Badge { get; } = badge;
    }

    private readonly IGlowSurfaceFactory _factory;
    private readonly IDisplayMetrics _metrics;
    private readonly Dictionary<string, Entry> _entries = new();

    public OverlayController(IGlowSurfaceFactory factory, IDisplayMetrics metrics)
    {
        _factory = factory;
        _metrics = metrics;
    }

    public IReadOnlyCollection<string> ActiveIds => _entries.Keys.Order(StringComparer.Ordinal).ToArray();

    public GlowLayout? LayoutFor(string id) => _entries.TryGetValue(id, out var e) ? e.Layout : null;

    /// <summary>Makes exactly <paramref name="targets"/> the set of visible glows.</summary>
    public void Apply(IEnumerable<GlowTarget> targets)
    {
        var wanted = new Dictionary<string, GlowTarget>();
        foreach (var target in targets)
        {
            if (GlowGeometry.IsUsable(target.Frame)) wanted[target.Id] = target;
        }

        foreach (var id in _entries.Keys.Where(id => !wanted.ContainsKey(id)).ToList()) Remove(id);

        foreach (var target in wanted.Values)
        {
            var layout = GlowGeometry.Layout(target.Frame, _metrics.DisplayFor(target.Frame), target.Badge);
            if (_entries.TryGetValue(target.Id, out var entry))
            {
                Move(entry, layout);
            }
            else
            {
                _entries[target.Id] = new Entry(_factory.Create(layout), layout, target.Badge);
            }
        }
    }

    /// <summary>
    /// Cheap per-frame update from window tracking. A null or unusable frame (minimized, closed,
    /// moved off-screen) removes that glow; ids with no glow are ignored.
    /// </summary>
    public void UpdateFrames(IReadOnlyDictionary<string, RectI?> frames)
    {
        foreach (var (id, frame) in frames)
        {
            if (!_entries.TryGetValue(id, out var entry)) continue;
            if (frame is not { } f || !GlowGeometry.IsUsable(f))
            {
                Remove(id);
                continue;
            }
            Move(entry, GlowGeometry.Layout(f, _metrics.DisplayFor(f), entry.Badge));
        }
    }

    public void RemoveAll()
    {
        foreach (var id in _entries.Keys.ToList()) Remove(id);
    }

    private static void Move(Entry entry, GlowLayout layout)
    {
        if (entry.Layout == layout) return;
        entry.Layout = layout;
        entry.Surface.Update(layout);
    }

    private void Remove(string id)
    {
        if (!_entries.Remove(id, out var entry)) return;
        entry.Surface.Dispose();
    }
}
