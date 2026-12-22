namespace Jellyfin.Plugin.Queue;

public sealed record RunningRefresh(string Name, double ElapsedSeconds);

/// <summary>
/// Follows refreshes of single films, episodes and tracks, which Jellyfin reports nothing for.
/// Each request gets a marker: a queue entry for an item that does not exist, at the lowest
/// priority. Jellyfin handles one entry at a time, so the marker leaves the queue only after the
/// item has been dealt with.
/// </summary>
public sealed class ItemRefreshes
{
    private readonly object _lock = new();
    private readonly Dictionary<Guid, Item> _items = new();

    public void Requested(Guid id, Guid marker, string name, DateTime at)
    {
        lock (_lock)
        {
            _items[id] = new Item(marker, name, at);
        }
    }

    public bool Any
    {
        get
        {
            lock (_lock)
            {
                return _items.Count > 0;
            }
        }
    }

    public IReadOnlyList<Guid> Markers
    {
        get
        {
            lock (_lock)
            {
                return _items.Values.Select(i => i.Marker).ToList();
            }
        }
    }

    /// <summary>Returns the refreshes that have ended since the last call.</summary>
    /// <param name="queued">Whether an id is still in Jellyfin's queue.</param>
    /// <param name="refreshed">When Jellyfin last refreshed an item.</param>
    /// <param name="now">The current time.</param>
    public IReadOnlyList<FinishedScan> Check(Func<Guid, bool> queued, Func<Guid, DateTime?> refreshed, DateTime now)
    {
        var done = new List<FinishedScan>();
        lock (_lock)
        {
            foreach (var (id, item) in _items.ToList())
            {
                if (queued(id))
                {
                    item.Started = null;
                    continue;
                }

                // A newer "last refreshed" time settles it sooner when more refreshes are waiting.
                var stamp = refreshed(id);
                if (queued(item.Marker) && !(stamp >= item.Requested))
                {
                    item.Started ??= now;
                    continue;
                }

                var at = stamp >= item.Requested ? stamp.Value : now;
                var from = item.Started is { } started && started < at ? started : item.Requested;
                done.Add(new FinishedScan(item.Name, at, Math.Round((at - from).TotalSeconds)));
                _items.Remove(id);
            }
        }

        return done;
    }

    /// <summary>Items Jellyfin is working on. Those still queued are listed with the queue.</summary>
    public IReadOnlyList<RunningRefresh> Running(DateTime now)
    {
        lock (_lock)
        {
            return _items.Values
                .Where(i => i.Started is not null)
                .Select(i => new RunningRefresh(i.Name, Math.Round((now - i.Started!.Value).TotalSeconds)))
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    private sealed class Item(Guid marker, string name, DateTime requested)
    {
        public Guid Marker { get; } = marker;

        public string Name { get; } = name;

        public DateTime Requested { get; } = requested;

        public DateTime? Started { get; set; }
    }
}
