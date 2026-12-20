using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Session;

namespace MixMeister8.Core.Library;

/// <summary>Disk cache of engine track analysis keyed by path, size, mtime, and version.</summary>
public static class AnalysisCache
{
    public const string Version = "a4";
    private static string CacheDir => Path.Combine(AppPaths.LocalCacheDir, "analysis");

    private static string? CachePath(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            ulong h = 1469598103934665603UL;
            foreach (byte b in Encoding.UTF8.GetBytes($"{Version}|{path}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}"))
                h = (h ^ b) * 1099511628211UL;
            return Path.Combine(CacheDir, $"{h:x16}.json");
        }
        catch { return null; }
    }

    public static TrackAnalysis? Get(string path)
    {
        var p = CachePath(path);
        if (p is null || !File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<TrackAnalysis>(File.ReadAllText(p)); }
        catch { return null; }
    }

    public static void Put(string path, TrackAnalysis analysis)
    {
        var p = CachePath(path);
        if (p is null) return;
        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(p, JsonSerializer.Serialize(analysis));
        }
        catch { }
    }

    public static TrackAnalysis? AnalyzeCached(string path)
    {
        if (Get(path) is { } cached) return cached;
        try
        {
            var a = EngineApi.Analyze(path);
            Put(path, a);
            return a;
        }
        catch { return null; }
    }
}

/// <summary>
/// MixMeister 8's own library store (%APPDATA%\MixMeister 8\Library.json): parallel background
/// analysis and FileSystemWatcher monitored folders, displayed alongside any MixMeister catalog.
/// </summary>
public sealed class Library8
{
    public static Library8 Shared { get; } = new();

    public sealed class Entry
    {
        public string Path { get; set; } = "";
        public string FileId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
        public string Genre { get; set; } = "";
        public string Composer { get; set; } = "";
        public string Year { get; set; } = "";
        public string Comments { get; set; } = "";
        public int TrackNumber { get; set; }
        public int Bitrate { get; set; }
        public DateTime DateAdded { get; set; } = DateTime.Now;
        public double? Seconds { get; set; }
        public double? Bpm { get; set; }
        public int? KeyTonic { get; set; }
        public bool? KeyMinor { get; set; }
        public bool? Failed { get; set; }
    }

    private sealed class Store
    {
        public List<Entry> Entries { get; set; } = new();
        public List<string> Monitored { get; set; } = new();
    }

    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".wav", ".aif", ".aiff", ".aifc", ".flac", ".wma"
    };

    private readonly string _storePath;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _parallelism;
    private readonly List<FileSystemWatcher> _watchers = new();
    private CancellationTokenSource _cts = new();
    private Store _store = new();
    private DateTime _started;

    public int Total { get; private set; }
    public int Done { get; private set; }
    public bool IsBusy => Done < Total;
    public IReadOnlyList<string> Monitored { get { lock (_lock) return _store.Monitored.ToList(); } }

    public event Action? ProgressChanged;

    private Library8()
    {
        _storePath = Environment.GetEnvironmentVariable("MM8_LIBRARY")
            ?? Path.Combine(AppPaths.AppDataDir, "Library.json");
        int workers = Math.Max(1, Environment.ProcessorCount - 2);
        _parallelism = new SemaphoreSlim(workers, workers);
        try
        {
            if (File.Exists(_storePath))
                _store = JsonSerializer.Deserialize<Store>(File.ReadAllText(_storePath)) ?? new Store();
        }
        catch { _store = new Store(); }
    }

    public void Start()
    {
        Publish();
        List<string> pending;
        lock (_lock)
        {
            pending = _store.Entries.Where(e => e.Bpm is null && e.Failed != true).Select(e => e.Path).ToList();
        }
        foreach (string p in pending) Enqueue(p);
        if (Monitored.Count > 0) { ScanMonitored(); Watch(); }
    }

    public int Add(IEnumerable<string> paths)
    {
        var files = new List<string>();
        foreach (string p in paths)
        {
            if (Directory.Exists(p))
            {
                try
                {
                    foreach (string f in Directory.EnumerateFiles(p, "*.*", SearchOption.AllDirectories))
                    {
                        if (SupportedExtensions.Contains(Path.GetExtension(f))) files.Add(f);
                    }
                }
                catch { }
            }
            else if (File.Exists(p) && SupportedExtensions.Contains(Path.GetExtension(p)))
            {
                files.Add(p);
            }
        }

        List<string> newlyAdded;
        lock (_lock)
        {
            var have = new HashSet<string>(_store.Entries.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            var cat = MixSession.Shared.Catalog;
            newlyAdded = files.Where(f => !have.Contains(f) && !cat.HasPath(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (newlyAdded.Count == 0) return 0;
            foreach (string f in newlyAdded) _store.Entries.Add(CreateEntry(f));
            SaveLocked();
        }
        Publish();
        foreach (string f in newlyAdded) Enqueue(f);
        return newlyAdded.Count;
    }

    public void Remove(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            if (_store.Entries.RemoveAll(e => set.Contains(e.Path)) == 0) return;
            SaveLocked();
        }
        Publish();
    }

    public static string ComputeFileId(string path)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ulong size = (ulong)fs.Length;
            md5.AppendData(BitConverter.GetBytes(size));
            var buf = new byte[65536];
            int n = fs.Read(buf, 0, buf.Length);
            if (n > 0) md5.AppendData(buf.AsSpan(0, n));
        }
        catch
        {
            md5.AppendData(Encoding.UTF8.GetBytes(path));
        }
        return Convert.ToHexString(md5.GetHashAndReset());
    }

    private static Entry CreateEntry(string path)
    {
        var e = new Entry
        {
            Path = path,
            FileId = ComputeFileId(path),
            Title = Path.GetFileNameWithoutExtension(path),
            DateAdded = DateTime.Now,
        };
        TryReadId3Tags(path, e);
        return e;
    }

    /// <summary>Lightweight ID3v2 / ID3v1 tag reader (zero external dependencies).</summary>
    private static void TryReadId3Tags(string path, Entry e)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 10) return;
            Span<byte> hdr = stackalloc byte[10];
            fs.ReadExactly(hdr);
            if (hdr[0] == 'I' && hdr[1] == 'D' && hdr[2] == '3')
            {
                int ver = hdr[3];
                int tagSize = ((hdr[6] & 0x7F) << 21) | ((hdr[7] & 0x7F) << 14) | ((hdr[8] & 0x7F) << 7) | (hdr[9] & 0x7F);
                int readLen = Math.Min(tagSize, 262144);
                var data = new byte[readLen];
                int got = fs.Read(data, 0, readLen);
                int pos = 0;
                while (ver >= 3 && pos + 10 <= got)
                {
                    if (data[pos] == 0) break;
                    string id = Encoding.ASCII.GetString(data, pos, 4);
                    int fsize = ver == 4
                        ? ((data[pos + 4] & 0x7F) << 21) | ((data[pos + 5] & 0x7F) << 14) | ((data[pos + 6] & 0x7F) << 7) | (data[pos + 7] & 0x7F)
                        : (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
                    pos += 10;
                    if (fsize <= 0 || pos + fsize > got) break;
                    if (id.StartsWith('T') && fsize > 1)
                    {
                        string val = DecodeId3Text(data, pos, fsize).Trim('\0', ' ');
                        if (!string.IsNullOrEmpty(val))
                        {
                            switch (id)
                            {
                                case "TIT2": e.Title = val; break;
                                case "TPE1": e.Artist = val; break;
                                case "TALB": e.Album = val; break;
                                case "TCON": e.Genre = val; break;
                                case "TCOM": e.Composer = val; break;
                                case "TYER": case "TDRC": e.Year = val.Length >= 4 ? val[..4] : val; break;
                                case "TRCK":
                                    if (int.TryParse(val.Split('/')[0], out int tn)) e.TrackNumber = tn;
                                    break;
                            }
                        }
                    }
                    pos += fsize;
                }
            }
        }
        catch { /* best-effort metadata */ }
    }

    private static string DecodeId3Text(byte[] data, int offset, int len)
    {
        byte enc = data[offset];
        int start = offset + 1, count = len - 1;
        return enc switch
        {
            0 => Encoding.Latin1.GetString(data, start, count),
            1 => DecodeUtf16Bom(data, start, count),
            2 => Encoding.BigEndianUnicode.GetString(data, start, count),
            3 => Encoding.UTF8.GetString(data, start, count),
            _ => Encoding.UTF8.GetString(data, start, count),
        };
    }

    private static string DecodeUtf16Bom(byte[] data, int start, int count)
    {
        if (count >= 2 && data[start] == 0xFE && data[start + 1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(data, start + 2, count - 2);
        if (count >= 2 && data[start] == 0xFF && data[start + 1] == 0xFE)
            return Encoding.Unicode.GetString(data, start + 2, count - 2);
        return Encoding.Unicode.GetString(data, start, count);
    }

    private void Enqueue(string path)
    {
        if (Done >= Total) { Total = 0; Done = 0; _started = DateTime.UtcNow; }
        Total++;
        ProgressChanged?.Invoke();
        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await _parallelism.WaitAsync(token);
                try
                {
                    if (token.IsCancellationRequested) return;
                    var a = AnalysisCache.AnalyzeCached(path);
                    Finished(path, a);
                }
                finally { _parallelism.Release(); }
            }
            catch (OperationCanceledException) { }
        }, token);
    }

    private void Finished(string path, TrackAnalysis? a)
    {
        lock (_lock)
        {
            Done++;
            var entry = _store.Entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                if (a is not null)
                {
                    entry.Bpm = a.Bpm;
                    entry.Seconds = a.Seconds;
                    if (!string.IsNullOrEmpty(a.Key)) { entry.KeyTonic = a.KeyTonic; entry.KeyMinor = a.KeyMinor; }
                }
                else entry.Failed = true;
            }
            SaveLocked();
        }
        Publish();
        ProgressChanged?.Invoke();
        if (!IsBusy)
            Log.Write($"library: {Total} songs analyzed in {(DateTime.UtcNow - _started).TotalSeconds:F1} s");
    }

    public void Cancel()
    {
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        Total = 0;
        Done = 0;
        ProgressChanged?.Invoke();
    }

    private void Publish()
    {
        List<LibraryItem> items;
        lock (_lock)
        {
            items = _store.Entries.Select((e, i) => new LibraryItem
            {
                Id = -(i + 1),
                Path = e.Path,
                FileId = e.FileId,
                Title = e.Title,
                Artist = e.Artist,
                Album = e.Album,
                Genre = e.Genre,
                Composer = e.Composer,
                Comments = e.Comments,
                Year = e.Year,
                TrackNumber = e.TrackNumber,
                Bpm = e.Bpm ?? 0,
                KeyNote = e.KeyTonic,
                Minor = e.KeyMinor ?? false,
                Seconds = e.Seconds ?? 0,
                Bitrate = e.Bitrate,
                DateAdded = e.DateAdded,
            }).ToList();
        }
        MixSession.Shared.Catalog.SetExtra(items);
        MixSession.Shared.NotifyLibraryChanged();
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_storePath, JsonSerializer.Serialize(_store));
        }
        catch { }
    }

    public void Monitor(IEnumerable<string> folders)
    {
        lock (_lock)
        {
            foreach (string f in folders)
                if (Directory.Exists(f) && !_store.Monitored.Contains(f, StringComparer.OrdinalIgnoreCase))
                    _store.Monitored.Add(f);
            SaveLocked();
        }
        ScanMonitored();
        Watch();
    }

    public void StopMonitoring(string folder)
    {
        lock (_lock)
        {
            _store.Monitored.RemoveAll(m => string.Equals(m, folder, StringComparison.OrdinalIgnoreCase));
            SaveLocked();
        }
        Watch();
    }

    public void StopMonitoringAll()
    {
        lock (_lock) { _store.Monitored.Clear(); SaveLocked(); }
        Watch();
    }

    private void ScanMonitored() => Add(Monitored);

    private void Watch()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        foreach (string dir in Monitored)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, EnableRaisingEvents = true };
                w.Created += (_, e) => { if (SupportedExtensions.Contains(Path.GetExtension(e.FullPath))) Add([e.FullPath]); };
                w.Renamed += (_, e) => { if (SupportedExtensions.Contains(Path.GetExtension(e.FullPath))) Add([e.FullPath]); };
                _watchers.Add(w);
            }
            catch { }
        }
    }
}
