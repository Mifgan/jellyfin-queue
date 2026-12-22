namespace Jellyfin.Plugin.Queue;

/// <summary>Estimates the time left from how quickly items have been leaving the queue.</summary>
public sealed class QueueEstimator
{
    // The page asks every few seconds. After a longer gap the old pace says nothing about now.
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(1);

    private readonly object _lock = new();
    private HashSet<Guid> _previous = new();
    private DateTime _since;
    private DateTime _last;
    private int _left;

    public double? SecondsLeft(IReadOnlyCollection<Guid> queue, DateTime now)
    {
        lock (_lock)
        {
            if (queue.Count == 0 || _previous.Count == 0 || now - _last > Gap)
            {
                _since = now;
                _left = 0;
            }
            else
            {
                var gone = _previous.Count(id => !queue.Contains(id));

                // Nothing leaves while a scan holds the queue up, so time only counts from the first item gone.
                if (_left == 0)
                {
                    _since = _last;
                }

                _left += gone;
            }

            _previous = queue.ToHashSet();
            _last = now;
            var seconds = (now - _since).TotalSeconds;
            return _left >= 5 && seconds >= 10 ? Math.Round(queue.Count * seconds / _left) : null;
        }
    }
}
