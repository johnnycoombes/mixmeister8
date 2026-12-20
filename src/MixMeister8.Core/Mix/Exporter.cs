using System.Globalization;
using System.Text;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;

namespace MixMeister8.Core.Mix;

/// <summary>
/// Offline mix export to WAV (16/24-bit), AIFF (16/24-bit), FLAC (24-bit), AAC/M4A (Windows Media Foundation),
/// and gapless Audio CD image (CUE/BIN), with EBU R128 loudness normalization and split by song or label.
/// </summary>
public static unsafe class Exporter
{
    public enum Kind { Aiff, Wav, Aac, Aiff24, Wav24, Flac }
    public enum Split { None, Songs, Labels }

    public sealed class Options
    {
        public int SampleRate { get; set; } = 44100;
        public double? NormalizeLufs { get; set; }
    }

    public static string KindTitle(Kind k) => k switch
    {
        Kind.Aiff => "AIFF (16 bits)",
        Kind.Wav => "WAV (16 bits)",
        Kind.Aac => "AAC (M4A)",
        Kind.Aiff24 => "AIFF (24 bits)",
        Kind.Wav24 => "WAV (24 bits)",
        Kind.Flac => "FLAC (24 bits, lossless)",
        _ => "WAV (16 bits)",
    };

    public static string KindExtension(Kind k) => k switch
    {
        Kind.Aiff or Kind.Aiff24 => "aif",
        Kind.Wav or Kind.Wav24 => "wav",
        Kind.Aac => "m4a",
        Kind.Flac => "flac",
        _ => "wav",
    };

    public static AudioFileWriter.Format ToWriterFormat(Kind k) => k switch
    {
        Kind.Aiff => AudioFileWriter.Format.Aiff16,
        Kind.Wav => AudioFileWriter.Format.Wav16,
        Kind.Aac => AudioFileWriter.Format.Aac,
        Kind.Aiff24 => AudioFileWriter.Format.Aiff24,
        Kind.Wav24 => AudioFileWriter.Format.Wav24,
        Kind.Flac => AudioFileWriter.Format.Flac24,
        _ => AudioFileWriter.Format.Wav16,
    };

    public static double BytesPerMinute(Kind k, int sr)
    {
        double baseRate = k switch
        {
            Kind.Aac => 1.9e6,
            Kind.Flac => 9.5e6,
            Kind.Aiff or Kind.Wav => 10.6e6,
            _ => 15.9e6,
        };
        return baseRate * sr / 44100.0;
    }

    public static string LastReport { get; private set; } = "";
    public static string? LastWarning { get; private set; }

    public static List<double> Cuts(Split split, MixLayout layout, PLDocument doc)
    {
        switch (split)
        {
            case Split.None:
                return [0.0];
            case Split.Songs:
                return [0.0, .. layout.Items.Where(i => !i.Overlay).Select(i => i.MixStart).Where(t => t > 0.5).OrderBy(t => t)];
            case Split.Labels:
            {
                var set = new HashSet<double> { 0.0 };
                foreach (var it in layout.Items)
                {
                    if (it.Overlay || it.Index >= doc.Tracks.Count) continue;
                    foreach (var m in doc.Tracks[it.Index].MarkersOf(MarkerKind.Label))
                    {
                        double t = Math.Round(it.ToMix(m.PosUs * 1e-6) * 100.0) / 100.0;
                        if (t >= 0) set.Add(t);
                    }
                }
                return set.OrderBy(t => t).ToList();
            }
            default:
                return [0.0];
        }
    }

    public static (double Lufs, double TruePeak) Measure(
        MixLayout layout, PLDocument doc, Func<int, string?> audioPath, int sampleRate,
        double preGainDb, double? ceilingDb, Func<double, bool> progress)
    {
        nint loud = NativeEngine.mmn_loud_new(sampleRate, 2);
        try
        {
            Render(layout, doc, audioPath, sampleRate, preGainDb, ceilingDb, progress, (l, r, n, _) =>
            {
                fixed (float* lp = l, rp = r)
                    NativeEngine.mmn_loud_add(loud, lp, rp, n);
            });
            return (NativeEngine.mmn_loud_integrated(loud), NativeEngine.mmn_loud_truepeak_db(loud));
        }
        finally
        {
            NativeEngine.mmn_loud_free(loud);
        }
    }

    public static void Render(
        MixLayout layout, PLDocument doc, Func<int, string?> audioPath, int sampleRate,
        double preGainDb, double? ceilingDb, Func<double, bool> progress,
        Action<float[], float[], int, double> sink)
    {
        long totalFrames = (long)Math.Round((layout.Total + 0.5) * sampleRate);
        if (totalFrames <= 0) return;

        using var renderer = new MixRenderer(layout, doc, audioPath, sampleRate, enableMaster: true,
                                             onlyTrack: null, preGainDb: preGainDb, ceilingDb: ceilingDb);
        if (renderer.ChainCount == 0 && doc.Tracks.Count > 0)
            throw new EngineException("Audio for no track could be found.");

        int lat = renderer.LatencyFrames;
        long end = totalFrames + lat;
        const int block = 1024;
        var outL = new float[block];
        var outR = new float[block];
        long k = 0;

        while (k < end)
        {
            int n = (int)Math.Min(block, end - k);
            renderer.RenderPlanar(outL, outR, n);
            if (k + n > lat)
            {
                int skip = (int)Math.Max(0, lat - k);
                int count = n - skip;
                double tMix = Math.Max(0, k + skip - lat) / (double)sampleRate;
                if (skip > 0)
                {
                    var sL = new float[count];
                    var sR = new float[count];
                    Array.Copy(outL, skip, sL, 0, count);
                    Array.Copy(outR, skip, sR, 0, count);
                    sink(sL, sR, count, tMix);
                }
                else
                {
                    sink(outL, outR, count, tMix);
                }
            }
            k += n;
            if ((k % (block * 64)) < block && !progress(Math.Min(1.0, (double)k / end)))
                throw new OperationCanceledException("Export cancelled.");
        }
        progress(1.0);
    }

    public static List<string> ToFiles(
        string basePath, Kind kind, Split split, MixLayout layout, PLDocument doc,
        Func<int, string?> audioPath, Options? options = null, Func<double, bool>? progress = null)
    {
        options ??= new Options();
        progress ??= _ => true;
        int sr = options.SampleRate > 0 ? options.SampleRate : 44100;
        LastReport = "";
        LastWarning = null;

        float postGain = 1.0f;
        double preGainDb = 0.0;
        double? ceilingDb = null;
        Func<double, bool> prog = progress;

        if (options.NormalizeLufs is double target)
        {
            var m = Measure(layout, doc, audioPath, sr, 0, null, f => progress(0.3 * f));
            double g = target - m.Lufs;
            if (!double.IsFinite(m.Lufs))
            {
                postGain = 1.0f;
                prog = f => progress(0.3 + 0.7 * f);
            }
            else if (g <= 0 || (double.IsFinite(m.TruePeak) && m.TruePeak + g <= -1.0))
            {
                double applied = double.IsFinite(m.TruePeak) && m.TruePeak + g > -1.0 ? -1.0 - m.TruePeak : g;
                postGain = (float)Math.Pow(10.0, applied / 20.0);
                LastReport = string.Format(CultureInfo.InvariantCulture,
                    "measured {0:F2} LUFS, true peak {1:F2} dBTP -> gain {2:+0.00;-0.00} dB (target {3:F1} LUFS)",
                    m.Lufs, m.TruePeak, applied, target);
                Log.Write("normalization: " + LastReport);
                prog = f => progress(0.3 + 0.7 * f);
            }
            else
            {
                // Gain before limiter (ceiling -1.5 dBFS), secant method (up to 3 passes).
                ceilingDb = -1.5;
                (double G, double L)? prev = null;
                double g1 = g;
                for (int iter = 0; iter < 3; iter++)
                {
                    preGainDb = g1;
                    int iterCopy = iter;
                    double l1 = Measure(layout, doc, audioPath, sr, preGainDb, ceilingDb,
                                        f => progress(0.3 + 0.15 * (iterCopy + f))).Lufs;
                    Log.Write(string.Format(CultureInfo.InvariantCulture, "normalization: +{0:F2} dB before limiter -> {1:F2} LUFS", g1, l1));
                    if (Math.Abs(target - l1) <= 0.2 || !double.IsFinite(l1)) break;
                    double slope = 1.0;
                    if (prev.HasValue && Math.Abs(g1 - prev.Value.G) > 0.01)
                        slope = Math.Clamp((l1 - prev.Value.L) / (g1 - prev.Value.G), 0.05, 1.5);
                    prev = (g1, l1);
                    g1 = Math.Clamp(g1 + (target - l1) / slope, 0.0, 24.0);
                    preGainDb = g1;
                }
                LastReport = string.Format(CultureInfo.InvariantCulture,
                    "measured {0:F2} LUFS (true peak {1:F2} dBTP); pre-limiter gain {2:+0.00;-0.00} dB (ceiling -1.5 dBFS) for {3:F1} LUFS",
                    m.Lufs, m.TruePeak, preGainDb, target);
                Log.Write("normalization: " + LastReport);
                double squash = preGainDb - (target - m.Lufs);
                if (squash > 6.0)
                {
                    LastWarning = string.Format(CultureInfo.InvariantCulture,
                        "To reach {0:F0} LUFS the limiter had to cut about {1:F0} dB of peaks (mix measured {2:F1} LUFS, true peak {3:F1} dBTP). A lower target will preserve more punch.",
                        target, squash, m.Lufs, m.TruePeak);
                }
                prog = f => progress(0.75 + 0.25 * f);
            }
        }

        var cuts = Cuts(split, layout, doc);
        string dir = Path.GetDirectoryName(basePath) ?? ".";
        string stem = Path.GetFileNameWithoutExtension(basePath);
        string ext = KindExtension(kind);
        var fmt = ToWriterFormat(kind);
        var urls = new List<string>();
        AudioFileWriter? writer = null;
        int nextCut = 1;

        void OpenPart(int index)
        {
            writer?.Dispose();
            string name = cuts.Count > 1 ? $"{stem} {index:D2}.{ext}" : $"{stem}.{ext}";
            string full = Path.Combine(dir, name);
            writer = new AudioFileWriter(full, fmt, sr);
            urls.Add(full);
        }

        try
        {
            OpenPart(1);
            Render(layout, doc, audioPath, sr, preGainDb, ceilingDb, prog, (l, r, n, t) =>
            {
                if (MathF.Abs(postGain - 1f) > 1e-6f)
                {
                    for (int i = 0; i < n; i++) { l[i] *= postGain; r[i] *= postGain; }
                }
                double dur = (double)n / sr;
                if (nextCut < cuts.Count && cuts[nextCut] < t + dur)
                {
                    int k = Math.Clamp((int)Math.Round((cuts[nextCut] - t) * sr), 0, n);
                    if (k > 0) writer!.Write(l, r, 0, k);
                    nextCut++;
                    OpenPart(nextCut);
                    if (k < n) writer!.Write(l, r, k, n - k);
                }
                else
                {
                    writer!.Write(l, r, 0, n);
                }
            });
        }
        finally
        {
            writer?.Dispose();
        }
        return urls;
    }

    /// <summary>Gapless Audio CD image: 16-bit 44.1 kHz BIN (2352-byte CD sectors) + CUE sheet.</summary>
    public static string CdImage(string dir, Split split, MixLayout layout, PLDocument doc,
                                 Func<int, string?> audioPath, Func<double, bool>? progress = null)
    {
        progress ??= _ => true;
        if (layout.Total > 80 * 60)
            throw new EngineException($"The mix is {(int)layout.Total / 60}:{(int)layout.Total % 60:D2} long and does not fit on an 80-minute CD.");

        Directory.CreateDirectory(dir);
        string binPath = Path.Combine(dir, "mix.bin");
        string cuePath = Path.Combine(dir, "mix.cue");
        var dither = new Dither();
        long bytesWritten = 0;

        using (var fs = new FileStream(binPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
        {
            Render(layout, doc, audioPath, 44100, 0, null, progress, (l, r, n, _) =>
            {
                var buf = new byte[n * 4];
                for (int i = 0; i < n; i++)
                {
                    short sl = dither.Sample16(l[i]);
                    short sr = dither.Sample16(r[i]);
                    buf[i * 4 + 0] = (byte)(sl & 0xFF);
                    buf[i * 4 + 1] = (byte)((sl >> 8) & 0xFF);
                    buf[i * 4 + 2] = (byte)(sr & 0xFF);
                    buf[i * 4 + 3] = (byte)((sr >> 8) & 0xFF);
                }
                fs.Write(buf);
                bytesWritten += buf.Length;
            });
            long rem = bytesWritten % 2352;
            if (rem != 0) fs.Write(new byte[2352 - rem]);
        }

        var sb = new StringBuilder();
        sb.AppendLine("FILE \"mix.bin\" BINARY");
        var names = layout.Items.Where(i => !i.Overlay).OrderBy(i => i.MixStart).Select(i => doc.Tracks[i.Index].Title).ToList();
        var cuts = Cuts(split, layout, doc).Take(99).ToList();
        for (int i = 0; i < cuts.Count; i++)
        {
            int frames = (int)Math.Round(cuts[i] * 75.0);
            sb.AppendLine($"  TRACK {i + 1:D2} AUDIO");
            if (split == Split.Songs && i < names.Count)
                sb.AppendLine($"    TITLE \"{names[i].Replace("\"", "'")}\"");
            sb.AppendLine($"    INDEX 01 {frames / 75 / 60:D2}:{(frames / 75) % 60:D2}:{frames % 75:D2}");
        }
        File.WriteAllText(cuePath, sb.ToString(), new UTF8Encoding(false));
        return cuePath;
    }
}
