namespace Jellyfin.Plugin.Queue;

/// <summary>Finds the subtitle files belonging to a video, the way Jellyfin names the ones it saves.</summary>
public static class SubtitleFiles
{
    private static readonly string[] Extensions = { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".smi" };

    public static HashSet<string> Find(string videoName, params string[] folders)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in folders.Where(Directory.Exists))
        {
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                if (Path.GetFileName(path).StartsWith(videoName + ".", StringComparison.Ordinal)
                    && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                {
                    found.Add(path);
                }
            }
        }

        return found;
    }

    /// <summary>The language in "Name.eng.forced.0.srt" is the part straight after the video's name.</summary>
    public static string Language(string videoName, string path)
    {
        var rest = Path.GetFileNameWithoutExtension(path);
        return rest.Length > videoName.Length + 1 ? rest[(videoName.Length + 1)..].Split('.')[0] : string.Empty;
    }
}
