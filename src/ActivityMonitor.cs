using System.Globalization;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Queue;

public sealed record QueuedItem(string Name, string Type, string Library, IReadOnlyList<string> MissingSubtitles, string? User);

public sealed record MissingSubtitle(Guid ItemId, string Name, string Library, string Language);

public sealed record SubtitleEvent(DateTime At, string Name, string Result, string Detail, Guid ItemId);

/// <summary>A manual download that Jellyfin is working on.</summary>
public sealed record DownloadRequest(Video Video, SubtitleEvent Entry, HashSet<string> FilesBefore);

public sealed record Status(
    bool ScheduledScanRunning,
    IReadOnlyList<ScanProgress> Scans,
    IReadOnlyList<RunningRefresh> Refreshes,
    IReadOnlyList<FinishedScan> FinishedScans,
    IReadOnlyList<QueuedItem> Queue,
    double? QueueSecondsLeft,
    IReadOnlyList<SubtitleEvent> SubtitleEvents);

/// <summary>Listens to Jellyfin and keeps what the dashboard page shows. Nothing is saved to disk.</summary>
public sealed class ActivityMonitor : IHostedService, IDisposable
{
    private readonly ILibraryManager _library;
    private readonly IFileSystem _files;
    private readonly IUserManager _users;
    private readonly IProviderManager _providers;
    private readonly ISubtitleManager _subtitles;
    private readonly ITaskManager _tasks;
    private readonly IEnumerable<ISubtitleProvider> _subtitleProviders;
    private readonly ILogger<ActivityMonitor> _logger;
    private readonly ScanTracker _tracker = new();
    private readonly QueueEstimator _estimator = new();
    private readonly FolderRefreshes _refreshes = new();
    private readonly ItemRefreshes _itemRefreshes = new();
    private Timer? _itemTimer;
    private readonly object _lock = new();
    private readonly List<SubtitleEvent> _events = new();
    private Dictionary<(Guid, string), MissingSubtitle> _missing = new();
    private ILookup<Guid, string> _missingLanguages = Array.Empty<MissingSubtitle>().ToLookup(m => m.ItemId, m => m.Language);
    private Dictionary<string, string> _settings = new();
    private Dictionary<Guid, QueuedItem> _queueNames = new();
    private bool _checking;
    private Dictionary<Guid, LibraryFolders> _folders = new();
    private DateTime _foldersAt;
    private Timer? _timer;
    private readonly SubtitleCheckSchedule _schedule = new();
    private static readonly TimeSpan CheckPeriod = TimeSpan.FromMinutes(15);

    public ActivityMonitor(
        ILibraryManager library,
        IProviderManager providers,
        ISubtitleManager subtitles,
        ITaskManager tasks,
        IEnumerable<ISubtitleProvider> subtitleProviders,
        IFileSystem files,
        IUserManager users,
        ILogger<ActivityMonitor> logger)
    {
        _library = library;
        _providers = providers;
        _subtitles = subtitles;
        _tasks = tasks;
        _subtitleProviders = subtitleProviders;
        _files = files;
        _users = users;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _providers.RefreshStarted += OnStarted;
        _providers.RefreshProgress += OnProgress;
        _providers.RefreshCompleted += OnCompleted;
        _subtitles.SubtitleDownloadFailure += OnFailure;
        _library.ItemAdded += OnItemAdded;
        _library.ItemUpdated += OnItemUpdated;
        _library.ItemRemoved += OnItemRemoved;
        _timer = new Timer(_ => CheckSubtitles(), null, TimeSpan.FromMinutes(1), CheckPeriod);
        _itemTimer = new Timer(_ => CheckItemRefreshes(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _providers.RefreshStarted -= OnStarted;
        _providers.RefreshProgress -= OnProgress;
        _providers.RefreshCompleted -= OnCompleted;
        _subtitles.SubtitleDownloadFailure -= OnFailure;
        _library.ItemAdded -= OnItemAdded;
        _library.ItemUpdated -= OnItemUpdated;
        _library.ItemRemoved -= OnItemRemoved;
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _itemTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _itemTimer?.Dispose();
    }

    /// <summary>Folders report their own progress, so only other items are followed from the request.</summary>
    public void ItemRefreshRequested(Guid itemId, DateTime at) => Track(() =>
    {
        if (_library.GetItemById(itemId) is { } item and not Folder)
        {
            var marker = Guid.NewGuid();
            _itemRefreshes.Requested(itemId, marker, RefreshName(item), at);

            // Nothing is refreshed for it: Jellyfin finds no such item and moves on.
            _providers.QueueRefresh(marker, new MetadataRefreshOptions(new DirectoryService(_files)), RefreshPriority.Low);
        }
    });

    private void CheckItemRefreshes()
    {
        if (!_itemRefreshes.Any)
        {
            return;
        }

        Track(() =>
        {
            var queued = _providers.GetRefreshQueue();
            foreach (var finished in _itemRefreshes.Check(queued.Contains, id => _library.GetItemById(id)?.DateLastRefreshed, DateTime.UtcNow))
            {
                _tracker.Add(finished);
            }
        });
    }

    public Status GetStatus()
    {
        // The scheduled library scan reports the same events and already has its own progress bar.
        var scheduled = ScheduledScanRunning();
        if (scheduled)
        {
            _tracker.Clear(_refreshes.IsSingle);
        }

        CheckItemRefreshes();
        var scans = _tracker.Active(DateTime.UtcNow);
        var queue = GetQueue(out var secondsLeft);
        lock (_lock)
        {
            return new Status(
                scheduled,
                scans,
                _itemRefreshes.Running(DateTime.UtcNow),
                _tracker.Finished(),
                queue,
                secondsLeft,
                _events.AsEnumerable().Reverse().ToList());
        }
    }

    private bool ScheduledScanRunning()
        => _tasks.ScheduledTasks.Any(t => t.ScheduledTask.Key == "RefreshLibrary" && t.State != TaskState.Idle);

    private void OnStarted(object? sender, Jellyfin.Data.Events.GenericEventArgs<BaseItem> e)
    {
        var item = e.Argument;
        Track(() =>
        {
            var map = FolderMap();
            var single = item is Folder and not CollectionFolder
                ? _refreshes.Started(item.Id, item.GetParents().Select(p => p.Id).ToList(), map.Keys.ToHashSet(), () => RefreshName(item))
                : null;
            if (single is not null)
            {
                _tracker.Started(single, item.Id, DateTime.UtcNow);
            }
            else if (map.TryGetValue(item.Id, out var library) && !ScheduledScanRunning())
            {
                _tracker.Started(library, item.Id, DateTime.UtcNow);
            }
        });
    }

    private void OnProgress(object? sender, Jellyfin.Data.Events.GenericEventArgs<Tuple<BaseItem, double>> e)
    {
        var (item, percent) = e.Argument;
        Track(() =>
        {
            if (_refreshes.Find(item.Id) is { } single)
            {
                _tracker.Progressed(single, item.Id, percent, DateTime.UtcNow);
            }
            else if (FolderMap().TryGetValue(item.Id, out var library) && !ScheduledScanRunning())
            {
                _tracker.Progressed(library, item.Id, percent, DateTime.UtcNow);
            }
        });
    }

    private void OnCompleted(object? sender, Jellyfin.Data.Events.GenericEventArgs<BaseItem> e)
    {
        var item = e.Argument;
        Track(() =>
        {
            if (_refreshes.Completed(item.Id) is { } single)
            {
                _tracker.Completed(single, item.Id, DateTime.UtcNow);
            }
            else if (FolderMap().TryGetValue(item.Id, out var library) && !ScheduledScanRunning())
            {
                _tracker.Completed(library, item.Id, DateTime.UtcNow);
            }
        });
    }

    // These run inside Jellyfin's scan, so a fault here must never reach it.
    private void Track(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Queue could not record scan progress");
        }
    }

    private string RefreshName(BaseItem item)
    {
        var name = item switch
        {
            MusicAlbum { AlbumArtists.Count: > 0 } album => $"{album.AlbumArtists[0]} - {DisplayName(album)}",
            Season season => $"{season.SeriesName} - {season.Name}",
            _ => DisplayName(item)
        };
        var library = _library.GetCollectionFolders(item).FirstOrDefault()?.Name;
        return library is null ? name : $"{name} ({library})";
    }

    // Only a library's own top folders count. Every subfolder reports too, and those are ignored.
    private Dictionary<Guid, LibraryFolders> FolderMap()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow - _foldersAt < TimeSpan.FromSeconds(30))
            {
                return _folders;
            }
        }

        var map = new Dictionary<Guid, LibraryFolders>();
        foreach (var (id, name, item) in Libraries())
        {
            if (item is CollectionFolder collection)
            {
                var ids = collection.GetPhysicalFolders().Select(f => f.Id).Distinct().ToList();
                var folders = new LibraryFolders(id, name, ids);
                foreach (var folder in ids)
                {
                    map[folder] = folders;
                }
            }
        }

        lock (_lock)
        {
            _folders = map;
            _foldersAt = DateTime.UtcNow;
            return _folders;
        }
    }

    private IEnumerable<(Guid Id, string Name, BaseItem Item)> Libraries()
    {
        foreach (var folder in _library.GetVirtualFolders())
        {
            if (Guid.TryParse(folder.ItemId, out var id) && _library.GetItemById(id) is { } item)
            {
                yield return (id, folder.Name, item);
            }
        }
    }

    private List<QueuedItem> GetQueue(out double? secondsLeft)
    {
        secondsLeft = null;
        HashSet<Guid> ids;
        try
        {
            ids = _providers.GetRefreshQueue();
            ids.ExceptWith(_itemRefreshes.Markers);
            secondsLeft = _estimator.SecondsLeft(ids, DateTime.UtcNow);
        }
        catch (InvalidOperationException)
        {
            // The queue changed while Jellyfin was copying it. The next refresh of the page gets it.
            return new List<QueuedItem>();
        }

        Dictionary<Guid, QueuedItem> known;
        lock (_lock)
        {
            known = _queueNames;
        }

        var current = new Dictionary<Guid, QueuedItem>();
        foreach (var id in ids)
        {
            if (known.TryGetValue(id, out var cached))
            {
                current[id] = cached with { MissingSubtitles = MissingFor(id) };
                continue;
            }

            if (_library.GetItemById(id) is not { } item)
            {
                continue;
            }

            var owner = item as CollectionFolder ?? _library.GetCollectionFolders(item).FirstOrDefault() as BaseItem;
            current[id] = new QueuedItem(DisplayName(item), item.GetBaseItemKind().ToString(), owner?.Name ?? string.Empty, MissingFor(id), OwnerName(item));
        }

        lock (_lock)
        {
            _queueNames = current;
        }

        return current.Values.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private List<string> MissingFor(Guid id)
    {
        lock (_lock)
        {
            return _missingLanguages[id].ToList();
        }
    }

    // Each user has their own views and playlists, which otherwise look alike in the list.
    private string? OwnerName(BaseItem item)
    {
        var id = item switch
        {
            UserView view => view.UserId,
            Playlist playlist => playlist.OwnerUserId,
            _ => null
        };
        var name = id is { } owner && owner != Guid.Empty ? _users.GetUserById(owner)?.Username : null;
        return string.IsNullOrEmpty(name) ? null : char.ToUpper(name[0], CultureInfo.CurrentCulture) + name[1..];
    }

    private static string DisplayName(BaseItem item)
        => item is Episode episode
            ? $"{episode.SeriesName} S{episode.ParentIndexNumber:00}E{episode.IndexNumber:00} - {episode.Name}"
            : item.ProductionYear is { } year ? $"{item.Name} ({year})" : item.Name;

    // The same search as Jellyfin's "Download missing subtitles" task.
    private void CheckSubtitles()
    {
        lock (_lock)
        {
            if (_checking)
            {
                // Look again shortly, so that the change which asked for this is not left waiting.
                _timer?.Change(SubtitleCheckSchedule.Settle, CheckPeriod);
                return;
            }

            _checking = true;
        }

        try
        {
            var searched = new List<(string Name, BaseItem Library, LibraryOptions Options)>();
            var settings = new Dictionary<string, string>();
            foreach (var (_, libraryName, library) in Libraries())
            {
                var options = _library.GetLibraryOptions(library);
                if (options.SubtitleDownloadLanguages is null
                    || _subtitleProviders.All(p => options.DisabledSubtitleFetchers.Contains(p.Name, StringComparer.OrdinalIgnoreCase)))
                {
                    continue;
                }

                settings[libraryName] = string.Join(
                    '|',
                    string.Join(',', options.SubtitleDownloadLanguages),
                    string.Join(',', options.DisabledSubtitleFetchers),
                    options.SkipSubtitlesIfAudioTrackMatches,
                    options.SkipSubtitlesIfEmbeddedSubtitlesPresent);
                searched.Add((libraryName, library, options));
            }

            bool settingsChanged;
            lock (_lock)
            {
                settingsChanged = settings.Count != _settings.Count || settings.Except(_settings).Any();
            }

            if (!_schedule.Start(DateTime.UtcNow, settingsChanged))
            {
                return;
            }

            var missing = new Dictionary<(Guid, string), MissingSubtitle>();
            foreach (var (libraryName, library, options) in searched)
            {
                foreach (var language in options.SubtitleDownloadLanguages!)
                {
                    var query = new InternalItemsQuery
                    {
                        MediaTypes = new[] { MediaType.Video },
                        IsVirtualItem = false,
                        IncludeItemTypes = new[] { BaseItemKind.Episode, BaseItemKind.Movie },
                        // Only the names are read, so leave out images, user data and other extras.
                        DtoOptions = new DtoOptions(false) { EnableImages = false, EnableUserData = false },
                        SourceTypes = new[] { SourceType.Library },
                        Parent = library,
                        Recursive = true,
                        IncludeOwnedItems = true
                    };

                    if (options.SkipSubtitlesIfAudioTrackMatches)
                    {
                        query.HasNoAudioTrackWithLanguage = language;
                    }

                    if (options.SkipSubtitlesIfEmbeddedSubtitlesPresent)
                    {
                        query.HasNoSubtitleTrackWithLanguage = language;
                    }
                    else
                    {
                        query.HasNoExternalSubtitleTrackWithLanguage = language;
                    }

                    foreach (var video in _library.GetItemList(query))
                    {
                        missing[(video.Id, language)] = new MissingSubtitle(video.Id, DisplayName(video), libraryName, language);
                    }
                }
            }

            lock (_lock)
            {
                // Anything that left the list and still exists has gained its subtitle, unless the
                // library's subtitle settings changed in between.
                foreach (var (key, old) in _missing)
                {
                    if (!missing.ContainsKey(key)
                        && settings.TryGetValue(old.Library, out var now)
                        && _settings.TryGetValue(old.Library, out var before)
                        && now == before
                        && _library.GetItemById(old.ItemId) is not null
                        && !_events.Any(e => e.Result == "Downloaded" && e.ItemId == old.ItemId && e.Detail == old.Language))
                    {
                        AddEvent(new SubtitleEvent(DateTime.UtcNow, old.Name, "Found", old.Language, old.ItemId));
                    }
                }

                _missing = missing;
                _missingLanguages = missing.Values.ToLookup(m => m.ItemId, m => m.Language);
                _settings = settings;
            }
        }
        catch (Exception ex)
        {
            _schedule.Changed();
            _logger.LogWarning(ex, "Queue could not check for missing subtitles");
        }
        finally
        {
            lock (_lock)
            {
                _checking = false;
            }
        }
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Video)
        {
            _schedule.Changed();
        }
    }

    // A removed folder may take videos with it, so any removal counts.
    private void OnItemRemoved(object? sender, ItemChangeEventArgs e) => _schedule.Changed();

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Video)
        {
            return;
        }

        lock (_lock)
        {
            if (!_missingLanguages.Contains(e.Item.Id))
            {
                _schedule.Changed();
                return;
            }
        }

        if (_schedule.Hurry(DateTime.UtcNow) is { } wait)
        {
            _timer?.Change(wait, CheckPeriod);
        }
    }

    private void OnFailure(object? sender, SubtitleDownloadFailureEventArgs e)
    {
        // Jellyfin rethrows its own error after this, so nothing here may throw over it.
        try
        {
            var entry = new SubtitleEvent(DateTime.UtcNow, DisplayName(e.Item), "Failed", $"{e.Provider}: {e.Exception.Message}", e.Item.Id);
            lock (_lock)
            {
                AddEvent(entry);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Queue could not record a failed subtitle download");
        }
    }

    /// <summary>Lists a manual download as under way. Never throws, as the download must go ahead.</summary>
    public DownloadRequest? BeginDownload(Guid itemId)
    {
        try
        {
            if (_library.GetItemById(itemId) is not Video video)
            {
                return null;
            }

            var entry = new SubtitleEvent(DateTime.UtcNow, DisplayName(video), "Downloading", string.Empty, itemId);
            var files = FilesFor(video);
            lock (_lock)
            {
                AddEvent(entry);
            }

            return new DownloadRequest(video, entry, files);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Queue could not record a subtitle download");
            return null;
        }
    }

    /// <summary>Jellyfin answers the browser the same way either way, so look for the new file.</summary>
    public void EndDownload(DownloadRequest? request)
    {
        if (request is null)
        {
            return;
        }

        try
        {
            var video = request.Video;
            var name = Path.GetFileNameWithoutExtension(video.Path);
            var added = FilesFor(video).Except(request.FilesBefore).FirstOrDefault();
            lock (_lock)
            {
                _events.RemoveAll(e => ReferenceEquals(e, request.Entry));

                // Jellyfin's own failure report, if it sent one, is already listed with the reason.
                var reported = _events.Any(e => e.Result == "Failed" && e.ItemId == video.Id && e.At >= request.Entry.At);
                if (added is not null)
                {
                    // The background check may have listed the same subtitle as found a moment ago.
                    var language = SubtitleFiles.Language(name, added);
                    _events.RemoveAll(e => e.Result == "Found" && e.ItemId == video.Id && e.Detail == language);
                    AddEvent(new SubtitleEvent(DateTime.UtcNow, request.Entry.Name, "Downloaded", language, video.Id));
                }
                else if (!reported)
                {
                    AddEvent(new SubtitleEvent(
                        DateTime.UtcNow,
                        request.Entry.Name,
                        "Failed",
                        "No subtitle was saved. A used-up daily download limit looks like this; Jellyfin's log has the reason.",
                        video.Id));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Queue could not check a subtitle download");
        }
    }

    private static HashSet<string> FilesFor(Video video)
        => SubtitleFiles.Find(Path.GetFileNameWithoutExtension(video.Path), video.ContainingFolderPath, video.GetInternalMetadataPath());

    private void AddEvent(SubtitleEvent entry)
    {
        _events.Add(entry);
        if (_events.Count > 500)
        {
            _events.RemoveAt(0);
        }
    }
}
