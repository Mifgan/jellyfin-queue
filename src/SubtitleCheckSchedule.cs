namespace Jellyfin.Plugin.Queue;

/// <summary>
/// Decides when the search for missing subtitles is worth its database queries: after videos or
/// subtitle settings change, and otherwise only now and then as a safety net.
/// </summary>
public sealed class SubtitleCheckSchedule
{
    /// <summary>How long to wait after a listed video changes, so that several changes lead to one check.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(20);

    /// <summary>The shortest time between checks that item updates can cause.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(2);

    /// <summary>A check runs this often even when nothing seems to have changed.</summary>
    public static readonly TimeSpan Fallback = TimeSpan.FromHours(1);

    private readonly object _lock = new();
    private DateTime _last = DateTime.MinValue;
    private bool _changed;
    private bool _hurried;

    /// <summary>A video was added, changed or removed. The next regular look picks it up.</summary>
    public void Changed()
    {
        lock (_lock)
        {
            _changed = true;
        }
    }

    /// <summary>
    /// A video listed as missing a subtitle changed. Returns how long to wait before looking, or null
    /// when an early look is already planned. Later updates never push that one back.
    /// </summary>
    public TimeSpan? Hurry(DateTime now)
    {
        lock (_lock)
        {
            _changed = true;
            if (_hurried)
            {
                return null;
            }

            _hurried = true;
            var wait = _last == DateTime.MinValue ? Settle : _last + Gap - now;
            return wait > Settle ? wait : Settle;
        }
    }

    /// <summary>Whether to search now. A yes counts as the search having started.</summary>
    public bool Start(DateTime now, bool settingsChanged)
    {
        lock (_lock)
        {
            _hurried = false;
            if (!_changed && !settingsChanged && now - _last < Fallback)
            {
                return false;
            }

            _changed = false;
            _last = now;
            return true;
        }
    }
}
