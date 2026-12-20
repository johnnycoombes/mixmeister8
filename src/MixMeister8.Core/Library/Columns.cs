namespace MixMeister8.Core.Library;

public readonly record struct ColumnDef(string Key, string Title, int Tag, string ToggleAction, double Width, bool Numeric);

public static class Columns
{
    public static readonly IReadOnlyList<ColumnDef> All =
    [
        new("Index", "#", 0, "toggleIndex:", 34, true),
        new("Title", "TITLE", 1, "toggleTitle:", 160, false),
        new("Artist", "ARTIST", 2, "toggleArtist:", 110, false),
        new("Bpm", "BPM", 3, "toggleBpm:", 58, true),
        new("Album", "ALBUM", 4, "toggleAlbum:", 90, false),
        new("Time", "TIME", 5, "toggleTime:", 52, true),
        new("Key", "KEY", 6, "toggleKey:", 46, false),
        new("KeyCode", "KEYCODE", 7, "toggleKeyCode:", 64, false),
        new("Transition", "TRANSITION", 0, "toggleTransition:", 120, false),
        new("Tweaked", "TWEAKED", 8, "toggleTweaked:", 60, false),
        new("Year", "YEAR", 9, "toggleYear:", 46, true),
        new("Genre", "GENRE", 10, "toggleGenre:", 80, false),
        new("Composer", "COMPOSER", 11, "toggleComposer:", 90, false),
        new("FileName", "FILENAME", 12, "toggleFileName:", 200, false),
        new("DateAdded", "DATE ADDED", 13, "toggleDateAdded:", 90, false),
        new("Rating", "RATING", 14, "toggleRating:", 60, false),
        new("Comments", "COMMENTS", 15, "toggleComments:", 120, false),
        new("Track", "TRACK", 16, "toggleTrack:", 44, true),
        new("BitRate", "BITRATE", 17, "toggleBitRate:", 56, true),
        new("Label", "LABEL", 18, "toggleLabel:", 80, false),
        new("User1", "USER 1", 19, "toggleUser1:", 70, false),
        new("User2", "USER 2", 20, "toggleUser2:", 70, false),
        new("Playlist", "PLAYLIST", 21, "togglePlaylist:", 60, false),
    ];

    public static ColumnDef? Def(string key) => All.FirstOrDefault(c => c.Key == key);
    public static ColumnDef? ByToggle(string action) => All.FirstOrDefault(c => c.ToggleAction == action);

    public static readonly string[] LibraryKeys = All.Where(c => c.Key is not ("Index" or "Transition")).Select(c => c.Key).ToArray();
    public static readonly string[] PlaylistKeys = All.Where(c => c.Key is not ("Tweaked" or "Playlist")).Select(c => c.Key).ToArray();

    public static List<(string Key, double Width)> LoadLayout(string prefix, IEnumerable<string> keys, IEnumerable<string> defaults)
    {
        var s = AppSettings.Current;
        var cols = new List<(int Order, string Key, double Width)>();
        foreach (string k in keys)
        {
            if (s.ColumnOrders.TryGetValue($"{prefix}{k}", out int order) && order >= 0)
            {
                double w = s.ColumnWidths.TryGetValue($"{prefix}{k}", out double savedW) ? Math.Max(savedW, 30) : (Def(k)?.Width ?? 80);
                cols.Add((order, k, w));
            }
        }
        if (cols.Count > 0) return cols.OrderBy(x => x.Order).Select(x => (x.Key, x.Width)).ToList();
        return defaults.Select(k => (k, Def(k)?.Width ?? 80)).ToList();
    }

    public static void SaveLayout(string prefix, IEnumerable<string> keys, IReadOnlyList<(string Key, double Width)> visible)
    {
        var s = AppSettings.Current;
        foreach (string k in keys)
        {
            int idx = -1;
            for (int i = 0; i < visible.Count; i++) if (visible[i].Key == k) { idx = i; break; }
            s.ColumnOrders[$"{prefix}{k}"] = idx;
            if (idx >= 0) s.ColumnWidths[$"{prefix}{k}"] = visible[idx].Width;
        }
        s.Save();
    }
}
