namespace Jellyfin.Plugin.Queue;

/// <summary>A library and the top-level folders that are scanned for it.</summary>
public sealed record LibraryFolders(Guid Id, string Name, IReadOnlyCollection<Guid> Folders);

public sealed record ScanProgress(Guid LibraryId, string Library, double Percent, int FoldersDone, int FolderCount, double ElapsedSeconds, double? SecondsLeft);

public sealed record FinishedScan(string Library, DateTime At, double Seconds);

/// <summary>Turns per-folder refresh events into progress per library.</summary>
public sealed class ScanTracker
{
    // Between two folders of one library nothing reports, so a part-finished scan is kept this long.
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly object _lock = new();
    private readonly Dictionary<Guid, Scan> _scans = new();
    private readonly List<FinishedScan> _finished = new();

    public void Started(LibraryFolders library, Guid folder, DateTime now)
    {
        lock (_lock)
        {
            // A folder starting again, or a start after a long silence, is a new scan. Whatever is
            // left of the earlier one never finished, or nobody looked, so its clock is not reused.
            if (_scans.TryGetValue(library.Id, out var old) && (old.Folders.ContainsKey(folder) || now - old.Last > Idle))
            {
                if (old.Running.Count == 0)
                {
                    Finish(library.Id, old, old.Last);
                }
                else
                {
                    _scans.Remove(library.Id);
                }
            }

            Set(library, folder, 0, now);
        }
    }

    public void Progressed(LibraryFolders library, Guid folder, double percent, DateTime now) => Set(library, folder, percent, now);

    public void Completed(LibraryFolders library, Guid folder, DateTime now)
    {
        lock (_lock)
        {
            if (!_scans.TryGetValue(library.Id, out var scan) || !scan.Folders.ContainsKey(folder))
            {
                return;
            }

            scan.Folders[folder] = 100;
            scan.Running.Remove(folder);
            scan.Last = now;
            Sample(scan, now);
            if (scan.Folders.Count >= scan.Expected && scan.Running.Count == 0)
            {
                Finish(library.Id, scan, now);
            }
        }
    }

    public IReadOnlyList<ScanProgress> Active(DateTime now)
    {
        lock (_lock)
        {
            foreach (var (id, scan) in _scans.Where(s => s.Value.Running.Count == 0 && now - s.Value.Last > Idle).ToList())
            {
                Finish(id, scan, scan.Last);
            }

            return _scans
                .Select(s => Describe(s.Key, s.Value, now))
                .OrderBy(s => s.Library, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
    }

    public IReadOnlyList<FinishedScan> Finished()
    {
        lock (_lock)
        {
            return _finished.AsEnumerable().Reverse().ToList();
        }
    }

    public void Add(FinishedScan finished)
    {
        lock (_lock)
        {
            _finished.Add(finished);
            if (_finished.Count > 50)
            {
                _finished.RemoveAt(0);
            }
        }
    }

    public void Clear(Func<Guid, bool> keep)
    {
        lock (_lock)
        {
            foreach (var id in _scans.Keys.Where(id => !keep(id)).ToList())
            {
                _scans.Remove(id);
            }
        }
    }

    private static ScanProgress Describe(Guid id, Scan scan, DateTime now)
    {
        var percent = scan.Folders.Values.Sum() / scan.Expected;
        var elapsed = Math.Max(0, (now - scan.Start).TotalSeconds);

        // Only the recent pace counts: Jellyfin's percentage jumps between stages, then crawls.
        Trim(scan, now);
        double? left = null;
        if (scan.Samples.Count > 0)
        {
            var (at, then) = scan.Samples.Peek();
            var span = (now - at).TotalSeconds;
            if (span >= 15 && percent - then >= 1)
            {
                left = Math.Round((100 - percent) * span / (percent - then));
            }
        }
        return new ScanProgress(
            id,
            scan.Name,
            Math.Round(percent, 1),
            scan.Folders.Count - scan.Running.Count,
            scan.Expected,
            Math.Round(elapsed),
            left);
    }

    private void Set(LibraryFolders library, Guid folder, double percent, DateTime now)
    {
        lock (_lock)
        {
            if (!_scans.TryGetValue(library.Id, out var scan))
            {
                _scans[library.Id] = scan = new Scan(library.Name, Math.Max(1, library.Folders.Count), now);
            }

            scan.Folders[folder] = Math.Clamp(percent, 0, 100);
            scan.Running.Add(folder);
            scan.Last = now;
            Sample(scan, now);
        }
    }

    private static void Sample(Scan scan, DateTime now)
    {
        var percent = scan.Folders.Values.Sum() / scan.Expected;

        // A jump is Jellyfin moving to its next stage, not work done at a steady pace.
        if (scan.Samples.Count > 0 && percent - scan.Latest > 5)
        {
            scan.Samples.Clear();
        }

        scan.Latest = percent;
        scan.Samples.Enqueue((now, percent));
        Trim(scan, now);
    }

    private static void Trim(Scan scan, DateTime now)
    {
        while (scan.Samples.Count > 1 && now - scan.Samples.Peek().At > Window)
        {
            scan.Samples.Dequeue();
        }
    }

    private void Finish(Guid id, Scan scan, DateTime at)
    {
        _scans.Remove(id);
        Add(new FinishedScan(scan.Name, at, Math.Round((at - scan.Start).TotalSeconds)));
    }

    private sealed class Scan(string name, int expected, DateTime start)
    {
        public DateTime Start { get; } = start;

        public string Name { get; } = name;

        public int Expected { get; } = expected;

        public Dictionary<Guid, double> Folders { get; } = new();

        public HashSet<Guid> Running { get; } = new();

        public DateTime Last { get; set; }

        public Queue<(DateTime At, double Percent)> Samples { get; } = new();

        public double Latest { get; set; }
    }
}
