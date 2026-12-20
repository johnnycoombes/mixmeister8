using System.Text.Json;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;

namespace MixMeister8.Core.Library;

/// <summary>
/// Per-song saved Tweaks (RIFF "MMDM" blobs) stored in %APPDATA%\MixMeister 8\Tweaks\&lt;FILE_ID&gt;\.
/// Byte-compatible with MixMeister 7.8 Tweaks and auto-imports any Tweaks from catalog.mdb.
/// </summary>
public static class TweakStore
{
    public static readonly string[] Presets = ["Preset - Beatmix", "Preset - Simple", "Preset - No Transition"];
    public const string QuickSaveName = "Quick Save";

    public sealed class Index
    {
        public List<Entry> Tweaks { get; set; } = new();
        public string? DefaultName { get; set; }
        public sealed class Entry { public string Name { get; set; } = ""; public string File { get; set; } = ""; }
    }

    public static event Action<string>? TweaksChanged;

    public static string Root => Path.Combine(AppPaths.AppDataDir, "Tweaks");
    private static string SongDir(string fileId) => Path.Combine(Root, fileId.ToUpperInvariant());
    private static string IndexPath(string fileId) => Path.Combine(SongDir(fileId), "index.json");

    private static HashSet<string>? _tweakedCache;

    public static void ResetCache() => _tweakedCache = null;

    public static Index LoadIndex(string fileId)
    {
        if (string.IsNullOrEmpty(fileId)) return new Index();
        string ip = IndexPath(fileId);
        if (File.Exists(ip))
        {
            try { return JsonSerializer.Deserialize<Index>(File.ReadAllText(ip)) ?? new Index(); }
            catch { return new Index(); }
        }
        var idx = new Index();
        if (MixSession.Shared.Catalog.Tweaks.TryGetValue(fileId.ToUpperInvariant(), out var imported) && imported.Count > 0)
        {
            Directory.CreateDirectory(SongDir(fileId));
            foreach (var t in imported)
            {
                string f = $"{Guid.NewGuid():N}.mmdm";
                try
                {
                    File.WriteAllBytes(Path.Combine(SongDir(fileId), f), t.Data);
                    idx.Tweaks.Add(new Index.Entry { Name = t.Name, File = f });
                    if (t.IsDefault) idx.DefaultName = t.Name;
                }
                catch { }
            }
            WriteIndex(idx, fileId);
        }
        return idx;
    }

    private static void WriteIndex(Index idx, string fileId)
    {
        Directory.CreateDirectory(SongDir(fileId));
        File.WriteAllText(IndexPath(fileId), JsonSerializer.Serialize(idx));
        if (_tweakedCache is not null)
        {
            string u = fileId.ToUpperInvariant();
            if (idx.Tweaks.Count == 0) _tweakedCache.Remove(u); else _tweakedCache.Add(u);
        }
        TweaksChanged?.Invoke(fileId);
    }

    public static List<string> Names(string fileId)
        => LoadIndex(fileId).Tweaks.Select(t => t.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Concat(Presets).ToList();

    public static bool HasTweaks(string fileId)
    {
        if (string.IsNullOrEmpty(fileId)) return false;
        if (_tweakedCache is null)
        {
            var set = new HashSet<string>(
                MixSession.Shared.Catalog.Tweaks.Where(kv => kv.Value.Count > 0).Select(kv => kv.Key),
                StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(Root))
            {
                foreach (string dir in Directory.EnumerateDirectories(Root))
                {
                    string ip = Path.Combine(dir, "index.json");
                    if (!File.Exists(ip)) continue;
                    try
                    {
                        var i = JsonSerializer.Deserialize<Index>(File.ReadAllText(ip));
                        string fid = Path.GetFileName(dir);
                        if (i is not null && i.Tweaks.Count > 0) set.Add(fid); else set.Remove(fid);
                    }
                    catch { }
                }
            }
            _tweakedCache = set;
        }
        return _tweakedCache.Contains(fileId.ToUpperInvariant());
    }

    public static byte[]? LoadData(string fileId, string name)
    {
        var e = LoadIndex(fileId).Tweaks.FirstOrDefault(x => x.Name == name);
        if (e is null) return null;
        string p = Path.Combine(SongDir(fileId), e.File);
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    public static void Save(string fileId, string name, byte[] blob)
    {
        var idx = LoadIndex(fileId);
        var existing = idx.Tweaks.FirstOrDefault(x => x.Name == name);
        string f = existing?.File ?? $"{Guid.NewGuid():N}.mmdm";
        Directory.CreateDirectory(SongDir(fileId));
        File.WriteAllBytes(Path.Combine(SongDir(fileId), f), blob);
        if (existing is null) idx.Tweaks.Add(new Index.Entry { Name = name, File = f });
        WriteIndex(idx, fileId);
    }

    public static void Rename(string fileId, string oldName, string newName)
    {
        var idx = LoadIndex(fileId);
        var e = idx.Tweaks.FirstOrDefault(x => x.Name == oldName);
        if (e is null || idx.Tweaks.Any(x => x.Name == newName)) return;
        e.Name = newName;
        if (idx.DefaultName == oldName) idx.DefaultName = newName;
        WriteIndex(idx, fileId);
    }

    public static void Delete(string fileId, string name)
    {
        var idx = LoadIndex(fileId);
        var e = idx.Tweaks.FirstOrDefault(x => x.Name == name);
        if (e is null) return;
        string p = Path.Combine(SongDir(fileId), e.File);
        try { if (File.Exists(p)) File.Delete(p); } catch { }
        idx.Tweaks.Remove(e);
        if (idx.DefaultName == name) idx.DefaultName = null;
        WriteIndex(idx, fileId);
    }

    public static void SetDefault(string fileId, string? name)
    {
        var idx = LoadIndex(fileId);
        idx.DefaultName = name;
        WriteIndex(idx, fileId);
    }

    public static string? DefaultName(string fileId) => LoadIndex(fileId).DefaultName;

    public static PLTrack? Apply(string name, PLTrack t, LibraryItem? item)
    {
        if (Presets.Contains(name)) return ApplyPreset(name, t, item);
        var blob = LoadData(t.FileId, name);
        if (blob is null) return null;
        try
        {
            var n = MixSession.Shared.EngineDoc.AddTweakTrack(blob);
            n.Path = t.Path;
            return n;
        }
        catch { return null; }
    }

    public static PLTrack? ApplyPreset(string name, PLTrack t, LibraryItem? item)
    {
        var it = item ?? MixSession.Shared.LibraryItemFor(t);
        if (it is null) return null;
        var n = DefaultMix.TrackFor(it);
        n.Path = t.Path;
        n.TransitionIn = t.TransitionIn;
        if (name == "Preset - Beatmix")
        {
            n.MixStyle = 0x22;
            n.TransitionOut = t.TransitionOut is null ? null : "Beatmix 8";
            return n;
        }
        n.MixStyle = 0x11;
        n.TransitionOut = t.TransitionOut is null ? null : (name == "Preset - Simple" ? "Simple Crossfade" : "No Transition");
        var a = AnalysisCache.AnalyzeCached(it.Path);
        double beat = 60.0 / (a?.Bpm ?? Math.Max(1.0, it.Bpm));
        double first = (a?.FirstBeatS ?? 0) + (a?.FirstSoundingBeat ?? 0) * beat;
        double len = (n.LengthUs ?? 0) * 1e-6;
        var filtered = new List<PLLayerItem>();
        foreach (var li in n.Layer)
        {
            if (!li.IsMarker) { filtered.Add(li); continue; }
            var m = li.Marker!.Clone();
            switch (m.Type)
            {
                case MarkerKind.AutoVolume:
                case MarkerKind.AutoVolumeIn:
                case MarkerKind.Tempo:
                    continue;
                case MarkerKind.IntroAnchor:
                case MarkerKind.OriginalTempo:
                    m.PosUs = (long)Math.Round(Math.Max(0, first) * 1e6);
                    break;
                case MarkerKind.OutroAnchor:
                    m.PosUs = (long)Math.Round(Math.Max(first, len - 16 * beat) * 1e6);
                    break;
            }
            filtered.Add(PLLayerItem.FromMarker(m));
        }
        n.Layer = filtered;
        return n;
    }

    /// <summary>Places a tweak track into slot `i`, remapping its effect instance IDs to avoid collisions.</summary>
    public static void Place(PLTrack incoming, int index, PLDocument d)
    {
        var n = incoming.Clone();
        uint next = 1;
        foreach (var e in d.MasterEffects) next = Math.Max(next, e.Slot + 1);
        for (int ti = 0; ti < d.Tracks.Count; ti++)
            if (ti != index)
                foreach (var e in d.Tracks[ti].Effects) next = Math.Max(next, e.Slot + 1);

        var map = new Dictionary<uint, uint>();
        foreach (var e in n.Effects) { map[e.Slot] = next; e.Slot = next; next++; }
        foreach (var li in n.Layer)
        {
            if (li.IsMarker && li.Marker!.Type == MarkerKind.EffectParam && map.TryGetValue(li.Marker.Flag >> 12, out uint mapped))
                li.Marker.Flag = (mapped << 12) | (li.Marker.Flag & 0xFFF);
        }
        if (n.FxViewSlot is int v && v > 0 && map.TryGetValue((uint)v, out uint mv)) n.FxViewSlot = (int)mv;
        n.TransitionIn = d.Tracks[index].TransitionIn;
        d.Tracks[index] = n;
    }

    public static bool SaveFromSession(string name, int trackIndex)
    {
        var s = MixSession.Shared;
        if (trackIndex < 0 || trackIndex >= s.Doc.Tracks.Count) return false;
        try
        {
            s.SyncEngine();
            Save(s.Doc.Tracks[trackIndex].FileId, name, s.EngineDoc.TweakBlob(trackIndex));
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Tweak {name}: could not save: {ex.Message}");
            return false;
        }
    }

    public static bool LoadIntoSession(string name, int trackIndex)
    {
        var s = MixSession.Shared;
        if (trackIndex < 0 || trackIndex >= s.Doc.Tracks.Count) return false;
        var applied = Apply(name, s.Doc.Tracks[trackIndex], null);
        if (applied is null) return false;
        s.Mutate("Load Tweak", d => Place(applied, trackIndex, d));
        return true;
    }

    public static void QuickSave(int trackIndex)
    {
        var s = MixSession.Shared;
        if (trackIndex < 0 || trackIndex >= s.Doc.Tracks.Count) return;
        if (SaveFromSession(QuickSaveName, trackIndex))
            SetDefault(s.Doc.Tracks[trackIndex].FileId, QuickSaveName);
    }

    public static List<PLTrack> WithDefaults(List<PLTrack> tracks, List<LibraryItem> items)
    {
        var res = new List<PLTrack>(tracks.Count);
        for (int i = 0; i < Math.Min(tracks.Count, items.Count); i++)
        {
            var t = tracks[i];
            var it = items[i];
            var def = DefaultName(it.FileId);
            if (def is not null && Apply(def, t, it) is { } applied)
            {
                applied.TransitionIn = null;
                applied.TransitionOut = null;
                res.Add(applied);
            }
            else res.Add(t);
        }
        return res;
    }
}
