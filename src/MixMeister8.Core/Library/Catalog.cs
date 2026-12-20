using System.Runtime.InteropServices;
using MixMeister8.Core.Engine;

namespace MixMeister8.Core.Library;

public sealed class LibraryItem
{
    public int Id { get; set; }
    public string Path { get; set; } = "";
    public string FileId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Composer { get; set; } = "";
    public string Label { get; set; } = "";
    public string Comments { get; set; } = "";
    public string Year { get; set; } = "";
    public string User1 { get; set; } = "";
    public string User2 { get; set; } = "";
    public int TrackNumber { get; set; }
    public int Rating { get; set; }
    public double Bpm { get; set; }
    public int? KeyNote { get; set; }   // 0 = C .. 11 = B
    public bool Minor { get; set; }
    public double Seconds { get; set; }
    public int Bitrate { get; set; }
    public DateTime? DateAdded { get; set; }
    public List<string> Categories { get; set; } = new();
    public bool Tweaked { get; set; }

    public static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    public string KeyText
    {
        get
        {
            if (KeyNote is not int k) return "";
            string n = NoteNames[((k % 12) + 12) % 12];
            return n + (Minor ? (n.Length == 1 ? " m" : "m") : "");
        }
    }

    /// <summary>Circle of fifths position starting at A minor = 1 (or C major = 1).</summary>
    public int? KeyCodeNumber
    {
        get
        {
            if (KeyNote is not int k) return null;
            int b = Minor ? 9 : 0;
            return (((k - b) * 7) % 12 + 12) % 12 + 1;
        }
    }

    public string KeyCode => KeyCodeNumber is int n ? char.ConvertFromUtf32(0x2460 + n - 1) : "";

    public string TimeText => Seconds > 0 ? $"{(int)Seconds / 60}:{(int)Seconds % 60:D2}" : "";

    public LibraryItem Clone() => new()
    {
        Id = Id, Path = Path, FileId = FileId, Title = Title, Artist = Artist, Album = Album, Genre = Genre,
        Composer = Composer, Label = Label, Comments = Comments, Year = Year, User1 = User1, User2 = User2,
        TrackNumber = TrackNumber, Rating = Rating, Bpm = Bpm, KeyNote = KeyNote, Minor = Minor,
        Seconds = Seconds, Bitrate = Bitrate, DateAdded = DateAdded, Categories = new(Categories), Tweaked = Tweaked,
    };
}

public readonly record struct CatalogTweak(string Name, byte[] Data, bool IsDefault);

/// <summary>
/// Reads an existing MixMeister SQLite catalog (catalog.mdb) without touching the original file:
/// copies it (including WAL/SHM) to a temp snapshot and queries read-only.
/// </summary>
public sealed class Catalog
{
    private readonly object _lock = new();
    private List<LibraryItem> _catalogItems = new();
    private List<LibraryItem> _extraItems = new();

    public IReadOnlyList<LibraryItem> Items { get; private set; } = Array.Empty<LibraryItem>();
    public IReadOnlyList<string> Categories { get; private set; } = Array.Empty<string>();
    public string? SourcePath { get; private set; }
    public Dictionary<string, List<CatalogTweak>> Tweaks { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> CandidatePaths()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        }.Where(r => !string.IsNullOrEmpty(r)).Distinct();

        string[] engines = ["MixMeister Engine 7", "MixMeister Engine Studio 7", "MixMeister Engine Express 7"];
        foreach (string root in roots)
            foreach (string eng in engines)
                yield return Path.Combine(root, "MixMeister Technology", eng, "catalog.mdb");
    }

    public static string? FindMixMeisterCatalog() => CandidatePaths().FirstOrDefault(File.Exists);

    public void Load(string path)
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"mm8-catalog-{Guid.NewGuid():N}.sqlite");
        try
        {
            Snapshot(path, tmp);
            if (NativeSqlite.sqlite3_open_v2(tmp, out nint db, NativeSqlite.SQLITE_OPEN_READONLY, 0) != NativeSqlite.SQLITE_OK)
                throw new EngineException("Cannot open MixMeister catalog");
            try
            {
                var cats = new Dictionary<int, string>();
                Query(db, "SELECT Z_PK, ZCATEGORYNAME FROM ZCATEGORY ORDER BY ZCATEGORYNAME", st =>
                {
                    cats[(int)NativeSqlite.sqlite3_column_int64(st, 0)] = NativeSqlite.ColumnText(st, 1);
                });

                var links = new Dictionary<int, List<string>>();
                try
                {
                    Query(db, "SELECT Z_1CATALOG1, Z_2CATEGORY FROM Z_1CATEGORY", st =>
                    {
                        int catPk = (int)NativeSqlite.sqlite3_column_int64(st, 1);
                        if (cats.TryGetValue(catPk, out var cname))
                        {
                            int itemPk = (int)NativeSqlite.sqlite3_column_int64(st, 0);
                            if (!links.TryGetValue(itemPk, out var list)) links[itemPk] = list = new();
                            list.Add(cname);
                        }
                    });
                }
                catch { /* optional join table */ }

                var outItems = new List<LibraryItem>();
                const string sql = """
                    SELECT Z_PK, ZFILENAME, ZMUSICFILEID, ZSONGTITLE, ZARTISTNAME, ZALBUMNAME, ZGENRE, ZCOMPOSER, ZLABEL,
                           ZCOMMENTS, ZYEAR, ZUSER1, ZUSER2, ZTRACKNUMBER, ZRATING, ZBPM, ZKEY, ZKEYFLAGS, ZSAMPLECOUNT,
                           ZSAMPLERATE, ZBITRATE, ZDATEADDED, ZDEFAULTTRACKPRESET FROM ZCATALOG
                    """;
                var refEpoch = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                Query(db, sql, st =>
                {
                    int pk = (int)NativeSqlite.sqlite3_column_int64(st, 0);
                    int keyFlags = NativeSqlite.sqlite3_column_int(st, 17);
                    double sr = NativeSqlite.sqlite3_column_int(st, 19);
                    double added = NativeSqlite.sqlite3_column_double(st, 21);
                    outItems.Add(new LibraryItem
                    {
                        Id = pk,
                        Path = NativeSqlite.ColumnText(st, 1),
                        FileId = NativeSqlite.ColumnText(st, 2).Replace("-", "").ToUpperInvariant(),
                        Title = NativeSqlite.ColumnText(st, 3),
                        Artist = NativeSqlite.ColumnText(st, 4),
                        Album = NativeSqlite.ColumnText(st, 5),
                        Genre = NativeSqlite.ColumnText(st, 6),
                        Composer = NativeSqlite.ColumnText(st, 7),
                        Label = NativeSqlite.ColumnText(st, 8),
                        Comments = NativeSqlite.ColumnText(st, 9),
                        Year = NativeSqlite.ColumnText(st, 10),
                        User1 = NativeSqlite.ColumnText(st, 11),
                        User2 = NativeSqlite.ColumnText(st, 12),
                        TrackNumber = NativeSqlite.sqlite3_column_int(st, 13),
                        Rating = NativeSqlite.sqlite3_column_int(st, 14),
                        Bpm = NativeSqlite.sqlite3_column_double(st, 15),
                        KeyNote = (keyFlags & 1) != 0 ? NativeSqlite.sqlite3_column_int(st, 16) % 12 : null,
                        Minor = (keyFlags & 1) != 0,
                        Seconds = sr > 0 ? NativeSqlite.sqlite3_column_int64(st, 18) / sr : 0,
                        Bitrate = NativeSqlite.sqlite3_column_int(st, 20),
                        DateAdded = added > 0 ? refEpoch.AddSeconds(added).ToLocalTime() : null,
                        Categories = links.TryGetValue(pk, out var cs) ? cs : new(),
                        Tweaked = NativeSqlite.sqlite3_column_type(st, 22) != NativeSqlite.SQLITE_NULL,
                    });
                });

                var tw = new Dictionary<string, List<CatalogTweak>>(StringComparer.OrdinalIgnoreCase);
                var byPk = outItems.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().FileId);
                try
                {
                    Query(db, """
                        SELECT p.ZCATALOG, p.ZTRACKPRESETNAME, p.ZTRACKPRESETDATA, (c.ZDEFAULTTRACKPRESET = p.Z_PK)
                        FROM ZTRACKPRESET p LEFT JOIN ZCATALOG c ON c.Z_PK = p.ZCATALOG
                        """, st =>
                    {
                        int pk = (int)NativeSqlite.sqlite3_column_int64(st, 0);
                        nint blobPtr = NativeSqlite.sqlite3_column_blob(st, 2);
                        int blobLen = NativeSqlite.sqlite3_column_bytes(st, 2);
                        if (!byPk.TryGetValue(pk, out var fid) || blobPtr == 0 || blobLen <= 0) return;
                        var data = new byte[blobLen];
                        Marshal.Copy(blobPtr, data, 0, blobLen);
                        if (!tw.TryGetValue(fid, out var list)) tw[fid] = list = new();
                        list.Add(new CatalogTweak(NativeSqlite.ColumnText(st, 1), data, NativeSqlite.sqlite3_column_int(st, 3) == 1));
                    });
                }
                catch { /* optional table */ }

                lock (_lock)
                {
                    Tweaks = tw;
                    _catalogItems = outItems;
                    Categories = cats.Values.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
                    SourcePath = path;
                    RebuildItemsLocked();
                }
            }
            finally
            {
                NativeSqlite.sqlite3_close(db);
            }
        }
        finally
        {
            foreach (string sfx in new[] { "", "-wal", "-shm" })
                try { if (File.Exists(tmp + sfx)) File.Delete(tmp + sfx); } catch { }
        }
    }

    public LibraryItem? FindByFileId(string fileId)
    {
        if (string.IsNullOrEmpty(fileId)) return null;
        string u = fileId.ToUpperInvariant();
        return Items.FirstOrDefault(x => string.Equals(x.FileId, u, StringComparison.OrdinalIgnoreCase));
    }

    public void SetExtra(List<LibraryItem> extra)
    {
        lock (_lock)
        {
            _extraItems = extra;
            RebuildItemsLocked();
        }
    }

    public bool HasPath(string path)
    {
        lock (_lock)
        {
            return _catalogItems.Any(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void RebuildItemsLocked()
    {
        var known = new HashSet<string>(_catalogItems.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
        Items = _catalogItems
            .Concat(_extraItems.Where(x => !known.Contains(x.Path)))
            .OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void Snapshot(string src, string dst)
    {
        foreach (string sfx in new[] { "", "-wal", "-shm" })
        {
            if (File.Exists(src + sfx))
                File.Copy(src + sfx, dst + sfx, overwrite: true);
        }
        if (NativeSqlite.sqlite3_open_v2(dst, out nint db, NativeSqlite.SQLITE_OPEN_READWRITE, 0) == NativeSqlite.SQLITE_OK)
        {
            NativeSqlite.sqlite3_exec(db, "PRAGMA wal_checkpoint(TRUNCATE)", 0, 0, out nint err);
            if (err != 0) NativeSqlite.sqlite3_free(err);
            NativeSqlite.sqlite3_close(db);
        }
    }

    private static void Query(nint db, string sql, Action<nint> onRow)
    {
        if (NativeSqlite.sqlite3_prepare_v2(db, sql, -1, out nint st, out _) != NativeSqlite.SQLITE_OK || st == 0)
            throw new EngineException(NativeSqlite.ErrorMessage(db));
        try
        {
            while (NativeSqlite.sqlite3_step(st) == NativeSqlite.SQLITE_ROW) onRow(st);
        }
        finally
        {
            NativeSqlite.sqlite3_finalize(st);
        }
    }
}
