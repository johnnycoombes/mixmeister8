using System.Globalization;
using System.Windows;
using MixMeister8.Audio;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;
using MixMeister8.Views;

namespace MixMeister8;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        // Optional --skin N override
        int skinArg = Array.IndexOf(args, "--skin");
        if (skinArg >= 0 && skinArg + 1 < args.Length && int.TryParse(args[skinArg + 1], out int sn) && sn >= 1 && sn <= Skin.All.Count)
            Theme.SetSkin(Skin.All[sn - 1], persist: false);
        else
            Theme.ApplyResources();

        // Headless CLI automation modes (--fxtest, --mmoffset, --lufs, --roundtrip, --dumpbpm, --exporttest)
        if (RunCliMode(args))
        {
            Shutdown(0);
            return;
        }

        string? initialMmp = args.FirstOrDefault(a => a.EndsWith(".mmp", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
        var main = new MainWindow(initialMmp);
        MainWindow = main;
        main.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Player.Shared.Dispose();
        base.OnExit(e);
    }

    private static bool RunCliMode(string[] args)
    {
        bool isCli = args.Any(a => a is "--fxtest" or "--mmoffset" or "--lufs" or "--roundtrip" or "--dumpbpm" or "--exporttest");
        if (!isCli) return false;
        AttachParentConsole();

        if (args.Contains("--fxtest"))
        {
            Console.WriteLine($"FXTEST {FxCatalog.BuiltIn.Count} built-in native DSP effects");
            foreach (var t in FxCatalog.All)
            {
                nint fx = NativeEngine.mmn_fx_new(t.DspKind, 44100, 2);
                Console.WriteLine($"FXTEST {(fx != 0 ? "ok  " : "FAIL")} {t.ListName} · {t.Params.Count} parameters · code {FxCatalog.FourCCString(t.Code)}");
                if (fx != 0) NativeEngine.mmn_fx_free(fx);
            }
            return true;
        }

        int offIdx = Array.IndexOf(args, "--mmoffset");
        if (offIdx >= 0 && offIdx + 1 < args.Length)
        {
            Console.WriteLine($"MMOFFSET {EngineApi.MixMeisterOffset(args[offIdx + 1])}");
            return true;
        }

        int lufsIdx = Array.IndexOf(args, "--lufs");
        if (lufsIdx >= 0 && lufsIdx + 1 < args.Length)
        {
            MeasureFileLufs(args[lufsIdx + 1]);
            return true;
        }

        int rtIdx = Array.IndexOf(args, "--roundtrip");
        if (rtIdx >= 0 && rtIdx + 1 < args.Length)
        {
            RunRoundTrip(args[rtIdx + 1]);
            return true;
        }

        if (args.Contains("--dumpbpm"))
        {
            string? mmp = args.FirstOrDefault(a => a.EndsWith(".mmp", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
            if (mmp is not null)
            {
                MixSession.Shared.Open(mmp);
                var L = MixSession.Shared.Layout;
                foreach (var it in L.Items)
                {
                    double mid = it.TempoAt((it.MixStart + it.MixEnd) * 0.5);
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "BPM {0,2} entry={1:F1} start={2:F1} mid={3:F1} end={4:F1}",
                        it.Index + 1, it.Tempo, it.TempoAt(it.MixStart), mid, it.TempoAt(it.MixEnd - 0.1)));
                }
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "TOTAL {0}:{1:D2} ({2:F1} s)", (int)L.Total / 60, (int)L.Total % 60, L.Total));
            }
            return true;
        }

        int expIdx = Array.IndexOf(args, "--exporttest");
        if (expIdx >= 0 && expIdx + 1 < args.Length)
        {
            string? mmp = args.FirstOrDefault(a => a.EndsWith(".mmp", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
            if (mmp is not null)
            {
                MixSession.Shared.Open(mmp);
                string outPath = args[expIdx + 1];
                var kind = args.Contains("--flac") ? Exporter.Kind.Flac : (args.Contains("--wav24") ? Exporter.Kind.Wav24 : Exporter.Kind.Wav);
                var split = args.Contains("--songs") ? Exporter.Split.Songs : (args.Contains("--labels") ? Exporter.Split.Labels : Exporter.Split.None);
                var opt = new Exporter.Options();
                int normIdx = Array.IndexOf(args, "--normalize");
                if (normIdx >= 0 && normIdx + 1 < args.Length && double.TryParse(args[normIdx + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double nl))
                    opt.NormalizeLufs = nl;
                var files = Exporter.ToFiles(outPath, kind, split, MixSession.Shared.Layout, MixSession.Shared.Doc, MixSession.Shared.AudioPath, opt);
                Console.WriteLine($"EXPORTTEST ok {files.Count} files: {string.Join(", ", files.Select(Path.GetFileName))} {Exporter.LastReport}");
            }
            return true;
        }

        return false;
    }

    private static unsafe void MeasureFileLufs(string path)
    {
        var (data, frames, sr) = EngineApi.DecodeStereo(path, 0);
        nint m = NativeEngine.mmn_loud_new(sr, 2);
        try
        {
            var l = new float[frames];
            var r = new float[frames];
            for (int i = 0; i < frames; i++) { l[i] = data[2 * i]; r[i] = data[2 * i + 1]; }
            fixed (float* lp = l, rp = r) NativeEngine.mmn_loud_add(m, lp, rp, frames);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "LUFS {0:F2} TP {1:F2}", NativeEngine.mmn_loud_integrated(m), NativeEngine.mmn_loud_truepeak_db(m)));
        }
        finally { NativeEngine.mmn_loud_free(m); }
    }

    private static void RunRoundTrip(string dir)
    {
        int ok = 0, total = 0;
        var bad = new List<string>();
        string tmp = Path.Combine(Path.GetTempPath(), $"mm8-rt-{Guid.NewGuid():N}.mmp");
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir, "*.mmp", SearchOption.AllDirectories))
            {
                total++;
                try
                {
                    using var e = new EngineDocument(f);
                    e.Write(e.Read());
                    e.Save(tmp);
                    if (File.ReadAllBytes(f).AsSpan().SequenceEqual(File.ReadAllBytes(tmp))) ok++;
                    else bad.Add(Path.GetFileName(f));
                }
                catch (Exception ex) { bad.Add($"{Path.GetFileName(f)} ({ex.Message})"); }
            }
            Console.WriteLine($"ROUNDTRIP {ok} of {total} identical" + (bad.Count > 0 ? $"; different: {string.Join(", ", bad.Take(5))}" : ""));
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private static void AttachParentConsole()
    {
        if (OperatingSystem.IsWindows()) AttachConsole(-1);
    }
}
