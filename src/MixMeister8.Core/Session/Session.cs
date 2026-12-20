using System.Collections.Concurrent;
using System.Text;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;

namespace MixMeister8.Core.Session;

public readonly record struct TrackedParam(int Track, uint Slot, int Param);

/// <summary>Undo/Redo stack for playlist mutations.</summary>
public sealed class UndoStack
{
    private sealed record Entry(string Name, PLDocument Before, PLDocument After);
    private readonly Stack<Entry> _undo = new();
    private readonly Stack<Entry> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoActionName => _undo.TryPeek(out var e) ? e.Name : null;
    public string? RedoActionName => _redo.TryPeek(out var e) ? e.Name : null;

    public void Push(string name, PLDocument before, PLDocument after)
    {
        _undo.Push(new Entry(name, before.Clone(), after.Clone()));
        _redo.Clear();
    }

    public PLDocument? Undo()
    {
        if (!_undo.TryPop(out var e)) return null;
        _redo.Push(e);
        return e.Before.Clone();
    }

    public PLDocument? Redo()
    {
        if (!_redo.TryPop(out var e)) return null;
        _undo.Push(e);
        return e.After.Clone();
    }

    public void Clear() { _undo.Clear(); _redo.Clear(); }
}

/// <summary>
/// Central session state: open .mmp playlist, library catalog, timeline layout, undo stack,
/// autosave recovery, and resolved audio file paths.
/// </summary>
public sealed class MixSession
{
    public static MixSession Shared { get; } = new();

    public Catalog Catalog { get; } = new();
    public EngineDocument EngineDoc { get; private set; } = new();
    public PLDocument Doc { get; private set; } = new();
    public string? FilePath { get; private set; }
    public MixLayout Layout { get; private set; } = MixLayout.Empty;
    public UndoStack Undo { get; } = new();
    public bool Dirty { get; set; }

    private int? _selectedTrack;
    public int? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            if (_selectedTrack == value) return;
            _selectedTrack = value;
            SelectionChanged?.Invoke();
        }
    }

    private TrackedParam? _trackedParam;
    public TrackedParam? TrackedParam
    {
        get => _trackedParam;
        set
        {
            if (_trackedParam == value) return;
            _trackedParam = value;
            ViewOptionsChanged?.Invoke();
        }
    }

    private int _strips = new[] { 2, 4, 6, 8 }.Contains(AppSettings.Current.Strips) ? AppSettings.Current.Strips : 4;
    public int Strips
    {
        get => _strips;
        set
        {
            int v = new[] { 2, 4, 6, 8 }.Contains(value) ? value : 4;
            if (_strips == v) return;
            _strips = v;
            AppSettings.Current.Strips = v;
            AppSettings.Current.Save();
            Relayout();
        }
    }

    private string?[] _resolved = Array.Empty<string?>();
    private (string Name, DateTime At)? _lastLight;

    public string Title => string.IsNullOrEmpty(FilePath) ? "untitled" : Path.GetFileName(FilePath);

    public event Action? PlaylistChanged;
    public event Action? LayoutChanged;
    public event Action? LibraryChanged;
    public event Action? SelectionChanged;
    public event Action? ViewOptionsChanged;
    public event Action? EffectsChanged;

    public void NotifyLibraryChanged() => LibraryChanged?.Invoke();
    public void NotifyViewOptionsChanged() => ViewOptionsChanged?.Invoke();
    public void NotifyEffectsChanged() => EffectsChanged?.Invoke();

    public void LoadLibraryAsync()
    {
        string? p = Catalog.FindMixMeisterCatalog();
        if (p is null) return;
        Task.Run(() =>
        {
            try
            {
                Catalog.Load(p);
                TweakStore.ResetCache();
                LibraryChanged?.Invoke();
                if (Doc.Tracks.Count > 0) { ResolveAll(); Relayout(); }
            }
            catch (Exception ex) { Log.Write($"MixMeister 8: library: {ex.Message}"); }
        });
    }

    public void NewPlaylist()
    {
        EngineDoc.Dispose();
        EngineDoc = new EngineDocument();
        Doc = new PLDocument();
        FilePath = null;
        Dirty = false;
        Undo.Clear();
        _selectedTrack = null;
        SelectionChanged?.Invoke();
        ResolveAll();
        Relayout();
    }

    public void Open(string path)
    {
        var e = new EngineDocument(path);
        var d = e.Read();
        EngineDoc.Dispose();
        EngineDoc = e;
        Doc = d;
        FilePath = path;
        Dirty = false;
        Undo.Clear();
        _selectedTrack = null;
        RecentFiles.Add(path);
        SelectionChanged?.Invoke();
        ResolveAll();
        Relayout();
    }

    public void Save(string path)
    {
        EngineDoc.Write(Doc);
        EngineDoc.Save(path);
        Doc = EngineDoc.Read();
        FilePath = path;
        Dirty = false;
        RecentFiles.Add(path);
        ClearRecovery();
        PlaylistChanged?.Invoke();
    }

    public void SyncEngine()
    {
        EngineDoc.Write(Doc);
        Doc = EngineDoc.Read();
    }

    // ---------- Autosave & Recovery ----------

    public static string RecoveryPath => Path.Combine(AppPaths.AppDataDir, "Recovery.mmp");

    public void Autosave()
    {
        if (!Dirty || Doc.Tracks.Count == 0) return;
        try
        {
            EngineDoc.Write(Doc);
            EngineDoc.Save(RecoveryPath);
            AppSettings.Current.RecoverySource = FilePath ?? "";
            AppSettings.Current.Save();
            Log.Write("recovery copy saved");
        }
        catch (Exception ex) { Log.Write($"recovery copy error: {ex.Message}"); }
    }

    public void ClearRecovery()
    {
        try { if (File.Exists(RecoveryPath)) File.Delete(RecoveryPath); } catch { }
        AppSettings.Current.RecoverySource = null;
        AppSettings.Current.Save();
    }

    public void OpenRecovery()
    {
        string? src = AppSettings.Current.RecoverySource;
        Open(RecoveryPath);
        RecentFiles.Remove(RecoveryPath);
        FilePath = string.IsNullOrEmpty(src) ? null : src;
        Dirty = true;
        PlaylistChanged?.Invoke();
    }

    // ---------- Mutations ----------

    public void Mutate(string actionName, Action<PLDocument> change)
    {
        var before = Doc.Clone();
        change(Doc);
        Undo.Push(actionName, before, Doc);
        Dirty = true;
        ResolveAll();
        Relayout();
    }

    public void MutateLight(string actionName, Action<PLDocument> change, bool coalesce = false)
    {
        var before = Doc.Clone();
        change(Doc);
        bool join = coalesce && _lastLight is { } last && last.Name == actionName && (DateTime.UtcNow - last.At).TotalSeconds < 1.0;
        if (!join) Undo.Push(actionName, before, Doc);
        _lastLight = (actionName, DateTime.UtcNow);
        Dirty = true;
        EffectsChanged?.Invoke();
        PlaylistChanged?.Invoke();
    }

    public void PerformUndo()
    {
        if (Undo.Undo() is not { } prev) return;
        Doc = prev;
        Dirty = true;
        ResolveAll();
        Relayout();
    }

    public void PerformRedo()
    {
        if (Undo.Redo() is not { } next) return;
        Doc = next;
        Dirty = true;
        ResolveAll();
        Relayout();
    }

    public void Relayout()
    {
        Layout = MixLayout.Build(Doc, _strips);
        LayoutChanged?.Invoke();
        PlaylistChanged?.Invoke();
        for (int i = 0; i < _resolved.Length; i++)
            if (_resolved[i] is { } r) Waveforms.Shared.Request(r);
    }

    public void ResolveAll()
    {
        string? baseDir = string.IsNullOrEmpty(FilePath) ? null : Path.GetDirectoryName(FilePath);
        _resolved = Doc.Tracks.Select(t => TrackLocator.Locate(t, Catalog, baseDir)).ToArray();
    }

    public string? AudioPath(int trackIndex) => trackIndex >= 0 && trackIndex < _resolved.Length ? _resolved[trackIndex] : null;

    public LibraryItem? LibraryItemFor(PLTrack t)
        => Catalog.FindByFileId(t.FileId)
           ?? Catalog.Items.FirstOrDefault(x => string.Equals(Path.GetFileName(x.Path), t.FileName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Locates a track's audio file across Windows and macOS paths stored inside .mmp playlists:
/// exact path -> library file_id -> next to playlist (or parent / 2 subfolders deep) -> library filename match.
/// </summary>
public static class TrackLocator
{
    public static string? Locate(PLTrack t, Catalog catalog, string? nearDir)
    {
        if (!string.IsNullOrEmpty(t.Path) && File.Exists(t.Path)) return t.Path;
        if (catalog.FindByFileId(t.FileId) is { } byId && File.Exists(byId.Path)) return byId.Path;
        string name = t.FileName;
        if (!string.IsNullOrEmpty(nearDir) && Directory.Exists(nearDir))
        {
            string? parent = Directory.GetParent(nearDir)?.FullName;
            foreach (string? dir in new[] { nearDir, parent })
            {
                if (string.IsNullOrEmpty(dir)) continue;
                string c = Path.Combine(dir, name);
                if (File.Exists(c)) return c;
            }
            if (Search(name, nearDir, 2) is { } hit) return hit;
        }
        var byName = catalog.Items.FirstOrDefault(x => string.Equals(Path.GetFileName(x.Path), name, StringComparison.OrdinalIgnoreCase) && File.Exists(x.Path));
        return byName?.Path;
    }

    private static string? Search(string name, string dir, int depth)
    {
        if (depth <= 0 || !Directory.Exists(dir)) return null;
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir))
                if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return f;
            foreach (string sub in Directory.EnumerateDirectories(dir))
                if (Search(name, sub, depth - 1) is { } hit) return hit;
        }
        catch { }
        return null;
    }
}

/// <summary>Background waveform computation and disk cache (%LOCALAPPDATA%\MixMeister 8\Cache\peaks).</summary>
public sealed class Waveforms
{
    public static Waveforms Shared { get; } = new();
    public const int Bins = 4096;
    public static bool UseDiskCache { get; set; } = true;

    private readonly ConcurrentDictionary<string, Wave> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string>? WaveformReady;

    public Wave? Get(string path) => _cache.TryGetValue(path, out var w) ? w : null;

    private static string? DiskKey(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            ulong h = 1469598103934665603UL;
            foreach (byte b in Encoding.UTF8.GetBytes($"v3|{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{Bins}"))
                h = (h ^ b) * 1099511628211UL;
            string dir = Path.Combine(AppPaths.LocalCacheDir, "peaks");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, $"{h:x16}.peaks");
        }
        catch { return null; }
    }

    private static Wave? LoadDisk(string path)
    {
        if (!UseDiskCache || DiskKey(path) is not { } u || !File.Exists(u)) return null;
        try
        {
            var bytes = File.ReadAllBytes(u);
            if (bytes.Length != 8 + Bins * 16) return null;
            double secs = BitConverter.ToDouble(bytes, 0);
            var peaks = new float[Bins];
            var bands = new float[Bins * 3];
            Buffer.BlockCopy(bytes, 8, peaks, 0, Bins * 4);
            Buffer.BlockCopy(bytes, 8 + Bins * 4, bands, 0, Bins * 12);
            return new Wave(peaks, bands, secs);
        }
        catch { return null; }
    }

    private static void SaveDisk(string path, Wave w)
    {
        if (!UseDiskCache || DiskKey(path) is not { } u || w.Peaks.Length != Bins || w.Bands.Length != Bins * 3) return;
        try
        {
            var bytes = new byte[8 + Bins * 16];
            BitConverter.TryWriteBytes(bytes.AsSpan(0, 8), w.Seconds);
            Buffer.BlockCopy(w.Peaks, 0, bytes, 8, Bins * 4);
            Buffer.BlockCopy(w.Bands, 0, bytes, 8 + Bins * 4, Bins * 12);
            File.WriteAllBytes(u, bytes);
        }
        catch { }
    }

    public void Request(string path)
    {
        if (_cache.ContainsKey(path) || !_pending.TryAdd(path, 0)) return;
        Task.Run(() =>
        {
            try
            {
                var w = LoadDisk(path);
                if (w is null)
                {
                    w = EngineApi.Peaks3(path, Bins);
                    SaveDisk(path, w);
                }
                _cache[path] = w;
                WaveformReady?.Invoke(path);
            }
            catch { }
            finally { _pending.TryRemove(path, out _); }
        });
    }
}
