namespace Jellyfin.Plugin.Queue;

/// <summary>
/// Picks out a folder refreshed by itself, such as one album or season. Every folder inside a
/// refresh reports too, so only the folder the refresh began with counts.
/// </summary>
public sealed class FolderRefreshes
{
    private readonly object _lock = new();
    private readonly HashSet<Guid> _refreshing = new();
    private readonly Dictionary<Guid, LibraryFolders> _singles = new();

    /// <summary>Returns what to track when this folder is one refreshed by itself.</summary>
    /// <param name="folder">The folder that started.</param>
    /// <param name="parents">Its parent folders.</param>
    /// <param name="libraryFolders">The top folders of all libraries.</param>
    /// <param name="name">The name to list it under.</param>
    public LibraryFolders? Started(Guid folder, IReadOnlyCollection<Guid> parents, IReadOnlySet<Guid> libraryFolders, Func<string> name)
    {
        lock (_lock)
        {
            _refreshing.Add(folder);
            if (_singles.TryGetValue(folder, out var known))
            {
                return known;
            }

            if (libraryFolders.Contains(folder) || !parents.Any(libraryFolders.Contains) || parents.Any(_refreshing.Contains))
            {
                return null;
            }

            return _singles[folder] = new LibraryFolders(folder, name(), new[] { folder });
        }
    }

    public LibraryFolders? Find(Guid folder)
    {
        lock (_lock)
        {
            return _singles.GetValueOrDefault(folder);
        }
    }

    public LibraryFolders? Completed(Guid folder)
    {
        lock (_lock)
        {
            _refreshing.Remove(folder);
            return _singles.Remove(folder, out var single) ? single : null;
        }
    }

    public bool IsSingle(Guid id) => Find(id) is not null;
}
