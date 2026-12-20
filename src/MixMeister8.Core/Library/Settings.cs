using System.Text.Json;

namespace MixMeister8.Core.Library;

/// <summary>Windows standard AppData / LocalAppData paths for MixMeister 8.</summary>
public static class AppPaths
{
    public static string AppDataDir
    {
        get
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(baseDir)) baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            string dir = Path.Combine(baseDir, "MixMeister 8");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LocalCacheDir
    {
        get
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(baseDir)) baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            string dir = Path.Combine(baseDir, "MixMeister 8", "Cache");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogsDir
    {
        get
        {
            string dir = Path.Combine(LocalCacheDir, "..", "Logs");
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}

public static class Log
{
    private static readonly object LockObj = new();
    public static string LogPath => Path.Combine(AppPaths.LogsDir, "MixMeister8.log");

    public static void Write(string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";
        lock (LockObj)
        {
            try { File.AppendAllText(LogPath, line); } catch { /* ignore logging failure */ }
        }
    }
}

/// <summary>Persistent JSON user preferences in %APPDATA%\MixMeister 8\settings.json.</summary>
public sealed class AppSettings
{
    private static readonly object LockObj = new();
    private static AppSettings? _instance;
    private static string FilePath => Path.Combine(AppPaths.AppDataDir, "settings.json");

    public static AppSettings Current
    {
        get
        {
            if (_instance is not null) return _instance;
            lock (LockObj)
            {
                if (_instance is not null) return _instance;
                try
                {
                    if (File.Exists(FilePath))
                    {
                        var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath));
                        if (loaded is not null) { _instance = loaded; return _instance; }
                    }
                }
                catch { /* fall back to defaults */ }
                _instance = new AppSettings();
                return _instance;
            }
        }
    }

    public string Skin { get; set; } = "Graphite";
    public int Strips { get; set; } = 4;
    public bool SnapToBeat { get; set; } = true;
    public int SnapPositionType { get; set; } = 1; // Quarter Note
    public bool ColorWaveforms { get; set; } = true;
    public int BottomTab { get; set; } = 1; // 0 = Song Slicer, 1 = Effects Rack
    public string? MainOutputDeviceId { get; set; }
    public string? PreviewOutputDeviceId { get; set; }
    public string? RecoverySource { get; set; }
    public int ExportKind { get; set; } = 1; // WAV 16
    public int ExportSampleRate { get; set; } = 44100;
    public int ExportNormalizeIndex { get; set; } = 0;
    public double WindowWidth { get; set; } = 1500;
    public double WindowHeight { get; set; } = 940;
    public List<string> RecentFiles { get; set; } = new();
    public Dictionary<string, int> ColumnOrders { get; set; } = new();
    public Dictionary<string, double> ColumnWidths { get; set; } = new();

    public void Save()
    {
        lock (LockObj)
        {
            try
            {
                string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(FilePath, json);
            }
            catch (Exception ex)
            {
                Log.Write($"settings save error: {ex.Message}");
            }
        }
    }
}

public static class RecentFiles
{
    public static IReadOnlyList<string> List => AppSettings.Current.RecentFiles;

    public static void Add(string path)
    {
        var list = AppSettings.Current.RecentFiles;
        list.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        AppSettings.Current.Save();
    }

    public static void Remove(string path)
    {
        AppSettings.Current.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        AppSettings.Current.Save();
    }

    public static void Clear()
    {
        AppSettings.Current.RecentFiles.Clear();
        AppSettings.Current.Save();
    }
}
