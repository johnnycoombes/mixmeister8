using System.Buffers.Binary;
using System.Text;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;

int passed = 0, failed = 0;

void Test(string name, Action body)
{
    try
    {
        body();
        Console.WriteLine($"  [PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void Assert(bool cond, string msg) { if (!cond) throw new Exception(msg); }

string repoRoot = FindRepoRoot();
Console.WriteLine($"MixMeister 8 Core & Native Engine Test Suite (engine {EngineApi.Version})");

Test("Engine version is 8.0.0", () =>
{
    Assert(EngineApi.Version == "8.0.0", $"Expected 8.0.0, got {EngineApi.Version}");
});

Test("Lossless .mmp round-trip across all real experiment playlists (byte-identical)", () =>
{
    string dir = Path.Combine(repoRoot, "engine", "validacion", "mmp-experimentos");
    var files = Directory.GetFiles(dir, "*.mmp");
    Assert(files.Length >= 10, $"Expected >=10 .mmp files, found {files.Length}");
    string tmp = Path.Combine(Path.GetTempPath(), $"mm8-cs-rt-{Guid.NewGuid():N}.mmp");
    try
    {
        foreach (string f in files)
        {
            using var doc = new EngineDocument(f);
            var pl = doc.Read();
            doc.Write(pl);
            doc.Save(tmp);
            byte[] a = File.ReadAllBytes(f);
            byte[] b = File.ReadAllBytes(tmp);
            Assert(a.AsSpan().SequenceEqual(b), $"Round-trip mismatch for {Path.GetFileName(f)} ({a.Length} vs {b.Length} bytes)");
        }
    }
    finally { if (File.Exists(tmp)) File.Delete(tmp); }
});

Test("All 15 built-in effects + Gain + Limiter + 3-band EQ instantiate and process audio", () =>
{
    Assert(FxCatalog.BuiltIn.Count == 15, $"Expected 15 built-in effects, got {FxCatalog.BuiltIn.Count}");
    const int n = 1024;
    var dryL = new float[n];
    var dryR = new float[n];
    for (int i = 0; i < n; i++)
    {
        dryL[i] = 0.4f * MathF.Sin(2 * MathF.PI * 440f * i / 44100f) + 0.2f * MathF.Sin(2 * MathF.PI * 120f * i / 44100f);
        dryR[i] = 0.4f * MathF.Sin(2 * MathF.PI * 554f * i / 44100f) + 0.2f * MathF.Sin(2 * MathF.PI * 120f * i / 44100f);
    }

    foreach (var t in FxCatalog.BuiltIn)
    {
        var e = FxCatalog.NewEffect(t, new PLDocument());
        var r = FxCatalog.Resolve(e);
        Assert(r.Native && r.Type == t, $"Failed to resolve {t.Name}");
        using var fx = new FxInstance(e, r, 44100);
        var l = (float[])dryL.Clone();
        var rch = (float[])dryR.Clone();
        fx.Process(l, rch, n);
        for (int i = 0; i < n; i++)
            Assert(float.IsFinite(l[i]) && float.IsFinite(rch[i]), $"{t.Name} produced NaN/Inf at sample {i}");
    }

    // 3-band EQ & Gain & Limiter native checks
    unsafe
    {
        foreach (int kind in new[] { NativeEngine.FX_GAIN, NativeEngine.FX_LIMITER, NativeEngine.FX_EQ3 })
        {
            nint h = NativeEngine.mmn_fx_new(kind, 44100, 2);
            Assert(h != 0, $"mmn_fx_new({kind}) failed");
            var l = (float[])dryL.Clone();
            var rch = (float[])dryR.Clone();
            fixed (float* lp = l, rp = rch) NativeEngine.mmn_fx_process(h, lp, rp, n);
            NativeEngine.mmn_fx_free(h);
        }
    }
});

Test("Real-time WSOLA stretcher: bit-identical at 1.0x and finite at 1.08x / reversed", () =>
{
    unsafe
    {
        const int sr = 44100;
        const int frames = sr * 2;
        var src = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            src[2 * i] = 0.5f * MathF.Sin(2 * MathF.PI * 440f * i / sr);
            src[2 * i + 1] = 0.5f * MathF.Cos(2 * MathF.PI * 440f * i / sr);
        }
        nint st = NativeEngine.mmn_stretcher_new(sr);
        Assert(st != 0, "mmn_stretcher_new failed");
        try
        {
            var outBuf = new float[1024 * 2];
            fixed (float* sp = src, op = outBuf)
            {
                NativeEngine.mmn_stretcher_render(st, sp, (nuint)frames, 1000, 1.0, 1.0, 0, op, 1024);
                for (int i = 0; i < 1024 * 2; i++)
                    Assert(outBuf[i] == src[2000 + i], $"Expected bit-identical passthrough at index {i}");

                NativeEngine.mmn_stretcher_reset(st);
                NativeEngine.mmn_stretcher_render(st, sp, (nuint)frames, 4000, 1.08, 1.0, 0, op, 1024);
                double energy = 0;
                for (int i = 0; i < 1024 * 2; i++) { Assert(float.IsFinite(outBuf[i]), "WSOLA NaN"); energy += outBuf[i] * outBuf[i]; }
                Assert(energy > 10.0, $"Expected audible stretched signal, energy={energy}");

                NativeEngine.mmn_stretcher_reset(st);
                NativeEngine.mmn_stretcher_render(st, sp, (nuint)frames, 40000, 1.0, 1.0, 1, op, 1024);
                double revEnergy = 0;
                for (int i = 0; i < 1024 * 2; i++) { Assert(float.IsFinite(outBuf[i]), "Reverse NaN"); revEnergy += outBuf[i] * outBuf[i]; }
                Assert(revEnergy > 10.0, $"Expected audible reversed signal, energy={revEnergy}");
            }
        }
        finally { NativeEngine.mmn_stretcher_free(st); }
    }
});

Test("End-to-end MixLayout + MixRenderer + WAV/AIFF/FLAC/CUE-BIN export + EBU R128 normalization", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"mm8-export-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        // Generate two synthetic 2-second 120 BPM WAV tracks
        string wav1 = Path.Combine(tmpDir, "track1.wav");
        string wav2 = Path.Combine(tmpDir, "track2.wav");
        WriteSineWav(wav1, 44100, 2.0, 220.0);
        WriteSineWav(wav2, 44100, 2.0, 330.0);

        // Verify decode + peaks3 + analyze via C API
        var wave = EngineApi.Peaks3(wav1, 256);
        Assert(Math.Abs(wave.Seconds - 2.0) < 0.02, $"Expected ~2s wave, got {wave.Seconds}");
        Assert(wave.Peaks.Max() > 0.4f, "Expected non-zero peaks");

        var doc = new PLDocument
        {
            Tracks =
            [
                new PLTrack
                {
                    Path = wav1, Bpm = 120, OriginalBpm = 120, BarUs = 2_000_000, LengthUs = 2_000_000, TransitionOut = "Beatmix 8",
                    Layer =
                    [
                        PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.IntroAnchor, PosUs = 0 }),
                        PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.OutroAnchor, PosUs = 1_500_000 }),
                        PLLayerItem.FromSegment(new PLSegment { SrcStartUs = 0, SrcEndUs = 2_000_000 }),
                    ],
                },
                new PLTrack
                {
                    Path = wav2, Bpm = 120, OriginalBpm = 120, BarUs = 2_000_000, LengthUs = 2_000_000, TransitionIn = "Beatmix 8",
                    Layer =
                    [
                        PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.IntroAnchor, PosUs = 0 }),
                        PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.OutroAnchor, PosUs = 2_000_000 }),
                        PLLayerItem.FromSegment(new PLSegment { SrcStartUs = 0, SrcEndUs = 2_000_000 }),
                    ],
                },
            ],
        };

        var layout = MixLayout.Build(doc, 4);
        Assert(layout.Items.Count == 2, "Expected 2 layout items");
        Assert(Math.Abs(layout.Items[1].MixStart - 1.5) < 0.02, $"Expected track 2 at 1.5s, got {layout.Items[1].MixStart}");
        Assert(Math.Abs(layout.Total - 3.5) < 0.02, $"Expected total 3.5s, got {layout.Total}");

        string? PathOf(int i) => i == 0 ? wav1 : wav2;

        // Export WAV 16-bit with -14 LUFS normalization
        var wavOut = Exporter.ToFiles(Path.Combine(tmpDir, "mix.wav"), Exporter.Kind.Wav, Exporter.Split.None, layout, doc, PathOf,
                                      new Exporter.Options { SampleRate = 44100, NormalizeLufs = -14.0 });
        Assert(wavOut.Count == 1 && File.Exists(wavOut[0]) && new FileInfo(wavOut[0]).Length > 100_000, "WAV export failed");

        // Export AIFF 24-bit split by songs
        var aiffOut = Exporter.ToFiles(Path.Combine(tmpDir, "split.aif"), Exporter.Kind.Aiff24, Exporter.Split.Songs, layout, doc, PathOf);
        Assert(aiffOut.Count == 2 && aiffOut.All(File.Exists), $"Expected 2 split AIFF files, got {aiffOut.Count}");
        Assert(Encoding.ASCII.GetString(File.ReadAllBytes(aiffOut[0]), 0, 4) == "FORM", "Invalid AIFF header");

        // Export native 24-bit FLAC
        var flacOut = Exporter.ToFiles(Path.Combine(tmpDir, "mix.flac"), Exporter.Kind.Flac, Exporter.Split.None, layout, doc, PathOf);
        Assert(flacOut.Count == 1 && File.Exists(flacOut[0]), "FLAC export failed");
        Assert(Encoding.ASCII.GetString(File.ReadAllBytes(flacOut[0]), 0, 4) == "fLaC", "Invalid FLAC header");

        // Export gapless Audio CD CUE/BIN
        string cuePath = Exporter.CdImage(Path.Combine(tmpDir, "cd"), Exporter.Split.Songs, layout, doc, PathOf);
        Assert(File.Exists(cuePath) && File.Exists(Path.Combine(tmpDir, "cd", "mix.bin")), "CD image export failed");
        long binSize = new FileInfo(Path.Combine(tmpDir, "cd", "mix.bin")).Length;
        Assert(binSize % 2352 == 0, $"BIN must be sector-aligned (2352), got {binSize}");
    }
    finally
    {
        MixRenderer.ClearDecodeCache();
        try { Directory.Delete(tmpDir, recursive: true); } catch { }
    }
});

Test("Tweak MMDM encode & decode round-trip via C API", () =>
{
    string mmp = Path.Combine(repoRoot, "engine", "validacion", "mmp-experimentos", "base.mmp");
    using var doc = new EngineDocument(mmp);
    var pl = doc.Read();
    Assert(pl.Tracks.Count > 0, "base.mmp has no tracks");
    byte[] blob = doc.TweakBlob(0);
    Assert(blob.Length > 12 && Encoding.ASCII.GetString(blob, 0, 4) == "RIFF" && Encoding.ASCII.GetString(blob, 8, 4) == "MMDM",
           "Expected RIFF MMDM tweak blob");
    var restored = doc.AddTweakTrack(blob);
    Assert(Math.Abs(restored.Bpm - pl.Tracks[0].Bpm) < 1e-3, "Restored tweak BPM mismatch");
});

Test("SlicerGrid BPM halving rescales even measure markers", () =>
{
    var markers = new List<long> { 0, 2_000_000, 4_000_000, 6_000_000, 8_000_000 };
    var rescaled = SlicerGrid.Rescale(markers, 2_000_000, 4_000_000);
    Assert(rescaled.SequenceEqual(new long[] { 0, 4_000_000, 8_000_000 }), $"Unexpected rescaled markers: {string.Join(",", rescaled)}");
});

Test("Similarity key/BPM compatibility & harmonic flow ordering", () =>
{
    var a = new LibraryItem { Title = "A", Bpm = 128, KeyNote = 9, Minor = true };  // A m (1)
    var b = new LibraryItem { Title = "B", Bpm = 130, KeyNote = 4, Minor = true };  // E m (2)
    var c = new LibraryItem { Title = "C", Bpm = 128, KeyNote = 3, Minor = true };  // D# m (7 - clash)
    Assert(Similarity.KeyCompatible(a, b), "A m and E m should be key compatible");
    Assert(!Similarity.KeyCompatible(a, c), "A m and D# m should not be key compatible");
    Assert(Similarity.BpmCompatible(a, b), "128 and 130 BPM should be compatible");
    var order = Similarity.FlowOrder([a, c, b]);
    Assert(order.SequenceEqual([0, 2, 1]), $"Expected flow order [0,2,1], got [{string.Join(",", order)}]");
});

Test("Windows & POSIX path resolution in TrackLocator", () =>
{
    string tmpDir = Path.Combine(Path.GetTempPath(), $"mm8-loc-{Guid.NewGuid():N}");
    Directory.CreateDirectory(tmpDir);
    try
    {
        string localFile = Path.Combine(tmpDir, "MyTrack.mp3");
        File.WriteAllBytes(localFile, [1, 2, 3]);
        var t = new PLTrack { Path = @"C:\OldPC\Music\MyTrack.mp3", FileId = "DEAD" };
        string? found = TrackLocator.Locate(t, new Catalog(), tmpDir);
        Assert(found == localFile, $"Expected {localFile}, got {found}");
    }
    finally { try { Directory.Delete(tmpDir, true); } catch { } }
});

Test("Catalog.Load reads MixMeister SQLite schema via NativeSqlite snapshot", () =>
{
    string tmpDb = Path.Combine(Path.GetTempPath(), $"mm8-cat-{Guid.NewGuid():N}.mdb");
    try
    {
        // Create a minimal MixMeister catalog.mdb using sqlite3 CLI or P/Invoke via reflection
        var sqliteType = typeof(Catalog).Assembly.GetType("MixMeister8.Core.Library.NativeSqlite")!;
        var openFn = sqliteType.GetMethod("sqlite3_open_v2")!;
        var execFn = sqliteType.GetMethod("sqlite3_exec")!;
        var closeFn = sqliteType.GetMethod("sqlite3_close")!;
        var openArgs = new object[] { tmpDb, (nint)0, 6 /* READWRITE | CREATE */, (nint)0 };
        int rc = (int)openFn.Invoke(null, openArgs)!;
        Assert(rc == 0, $"sqlite3_open_v2 failed: {rc}");
        nint db = (nint)openArgs[1];
        try
        {
            string ddl = """
                CREATE TABLE ZCATEGORY (Z_PK INTEGER PRIMARY KEY, ZCATEGORYNAME TEXT);
                CREATE TABLE Z_1CATEGORY (Z_1CATALOG1 INTEGER, Z_2CATEGORY INTEGER);
                CREATE TABLE ZCATALOG (Z_PK INTEGER PRIMARY KEY, ZFILENAME TEXT, ZMUSICFILEID TEXT, ZSONGTITLE TEXT,
                    ZARTISTNAME TEXT, ZALBUMNAME TEXT, ZGENRE TEXT, ZCOMPOSER TEXT, ZLABEL TEXT, ZCOMMENTS TEXT,
                    ZYEAR TEXT, ZUSER1 TEXT, ZUSER2 TEXT, ZTRACKNUMBER INTEGER, ZRATING INTEGER, ZBPM REAL,
                    ZKEY INTEGER, ZKEYFLAGS INTEGER, ZSAMPLECOUNT INTEGER, ZSAMPLERATE INTEGER, ZBITRATE INTEGER,
                    ZDATEADDED REAL, ZDEFAULTTRACKPRESET INTEGER);
                CREATE TABLE ZTRACKPRESET (Z_PK INTEGER PRIMARY KEY, ZCATALOG INTEGER, ZTRACKPRESETNAME TEXT, ZTRACKPRESETDATA BLOB);
                INSERT INTO ZCATEGORY VALUES (1, 'House');
                INSERT INTO Z_1CATEGORY VALUES (1, 1);
                INSERT INTO ZCATALOG VALUES (1, 'C:\Music\Test.mp3', 'aa-bb-cc', 'Test Track', 'DJ Test', 'Album',
                    'House', '', '', '', '2026', '', '', 1, 5, 128.0, 9, 1, 8820000, 44100, 320000, 700000000, NULL);
                """;
            var execArgs = new object[] { db, ddl, (nint)0, (nint)0, (nint)0 };
            int erc = (int)execFn.Invoke(null, execArgs)!;
            Assert(erc == 0, $"sqlite3_exec DDL failed: {erc}");
        }
        finally { closeFn.Invoke(null, [db]); }

        var cat = new Catalog();
        cat.Load(tmpDb);
        Assert(cat.Items.Count == 1, $"Expected 1 catalog item, got {cat.Items.Count}");
        Assert(cat.Categories.SequenceEqual(["House"]), "Expected category House");
        var it = cat.Items[0];
        Assert(it.Title == "Test Track" && it.FileId == "AABBCC", $"Unexpected item: {it.Title}/{it.FileId}");
        Assert(it.KeyText == "A m" && it.KeyCodeNumber == 1, $"Expected A m (1), got {it.KeyText} ({it.KeyCodeNumber})");
    }
    finally { try { if (File.Exists(tmpDb)) File.Delete(tmpDb); } catch { } }
});

Test("WPF XAML files are valid well-formed XML", () =>
{
    foreach (string xaml in Directory.GetFiles(Path.Combine(repoRoot, "src", "MixMeister8"), "*.xaml", SearchOption.AllDirectories))
    {
        var doc = System.Xml.Linq.XDocument.Load(xaml);
        Assert(doc.Root is not null, $"Empty XAML root in {xaml}");
    }
});

Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static void WriteSineWav(string path, int sr, double seconds, double hz)
{
    int frames = (int)(sr * seconds);
    var l = new float[frames];
    var r = new float[frames];
    for (int i = 0; i < frames; i++)
    {
        float v = 0.5f * MathF.Sin(2 * MathF.PI * (float)hz * i / sr);
        l[i] = v;
        r[i] = v;
    }
    using var w = new AudioFileWriter(path, AudioFileWriter.Format.Wav16, sr);
    w.Write(l, r, 0, frames);
}

static string FindRepoRoot()
{
    string dir = AppContext.BaseDirectory;
    while (!string.IsNullOrEmpty(dir))
    {
        if (Directory.Exists(Path.Combine(dir, "engine", "validacion"))) return dir;
        dir = Directory.GetParent(dir)?.FullName ?? "";
    }
    return Directory.GetCurrentDirectory();
}
