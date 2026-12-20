using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace MixMeister8.Core.Mix;

/// <summary>TPDF dither (+/- 1 LSB triangular noise) for clean 16-bit PCM quantization.</summary>
public struct Dither
{
    private ulong _state;
    public Dither() { _state = 0x9E37_79B9_7F4A_7C15UL; }

    private float NextRand()
    {
        ulong s = _state;
        s ^= s << 13;
        s ^= s >> 7;
        s ^= s << 17;
        _state = s;
        return (float)(s >> 40) / (1 << 24);
    }

    public short Sample16(float x)
    {
        double v = Math.Clamp(x, -1.0f, 1.0f) * 32767.0 + (NextRand() - NextRand());
        return (short)Math.Clamp((int)Math.Round(v), -32768, 32767);
    }

    public static int Sample24(float x)
    {
        double v = Math.Clamp(x, -1.0f, 1.0f) * 8388607.0;
        return Math.Clamp((int)Math.Round(v), -8388608, 8388607);
    }
}

/// <summary>
/// Streaming stereo audio file writer supporting WAV (16/24-bit), AIFF (16/24-bit),
/// native lossless FLAC (24-bit), and Media Foundation AAC/M4A.
/// </summary>
public sealed class AudioFileWriter : IDisposable
{
    public enum Format { Aiff16, Wav16, Aac, Aiff24, Wav24, Flac24 }

    private readonly string _path;
    private readonly Format _format;
    private readonly int _sampleRate;
    private FileStream? _stream;
    private Dither _dither = new();
    private long _totalFrames;
    private List<float>? _aacBuffer;
    private IncrementalHash? _flacMd5;
    private int _flacFrameNum;
    private const int FlacBlockSize = 4096;
    private readonly List<int> _flacPendingL = new(FlacBlockSize * 2);
    private readonly List<int> _flacPendingR = new(FlacBlockSize * 2);
    private bool _disposed;

    public AudioFileWriter(string path, Format format, int sampleRate)
    {
        _path = path;
        _format = format;
        _sampleRate = sampleRate;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (format == Format.Aac)
        {
            _aacBuffer = new List<float>(sampleRate * 2 * 10);
        }
        else
        {
            _stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 65536);
            WriteHeaderPlaceholder();
        }
    }

    private void WriteHeaderPlaceholder()
    {
        if (_stream is null) return;
        switch (_format)
        {
            case Format.Wav16:
            case Format.Wav24:
                _stream.Write(new byte[44]);
                break;
            case Format.Aiff16:
            case Format.Aiff24:
                _stream.Write(new byte[54]);
                break;
            case Format.Flac24:
                _flacMd5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
                // "fLaC" (4) + last metadata block header (4) + STREAMINFO (34) = 42 bytes
                _stream.Write(Encoding.ASCII.GetBytes("fLaC"));
                _stream.Write(new byte[38]);
                break;
        }
    }

    public void Write(float[] left, float[] right, int offset, int frames)
    {
        if (frames <= 0) return;
        _totalFrames += frames;

        switch (_format)
        {
            case Format.Wav16:
            {
                var buf = new byte[frames * 4];
                for (int i = 0; i < frames; i++)
                {
                    short l = _dither.Sample16(left[offset + i]);
                    short r = _dither.Sample16(right[offset + i]);
                    BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(i * 4, 2), l);
                    BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(i * 4 + 2, 2), r);
                }
                _stream!.Write(buf);
                break;
            }
            case Format.Wav24:
            {
                var buf = new byte[frames * 6];
                for (int i = 0; i < frames; i++)
                {
                    int l = Dither.Sample24(left[offset + i]);
                    int r = Dither.Sample24(right[offset + i]);
                    buf[i * 6 + 0] = (byte)(l & 0xFF);
                    buf[i * 6 + 1] = (byte)((l >> 8) & 0xFF);
                    buf[i * 6 + 2] = (byte)((l >> 16) & 0xFF);
                    buf[i * 6 + 3] = (byte)(r & 0xFF);
                    buf[i * 6 + 4] = (byte)((r >> 8) & 0xFF);
                    buf[i * 6 + 5] = (byte)((r >> 16) & 0xFF);
                }
                _stream!.Write(buf);
                break;
            }
            case Format.Aiff16:
            {
                var buf = new byte[frames * 4];
                for (int i = 0; i < frames; i++)
                {
                    short l = _dither.Sample16(left[offset + i]);
                    short r = _dither.Sample16(right[offset + i]);
                    BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(i * 4, 2), l);
                    BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(i * 4 + 2, 2), r);
                }
                _stream!.Write(buf);
                break;
            }
            case Format.Aiff24:
            {
                var buf = new byte[frames * 6];
                for (int i = 0; i < frames; i++)
                {
                    int l = Dither.Sample24(left[offset + i]);
                    int r = Dither.Sample24(right[offset + i]);
                    buf[i * 6 + 0] = (byte)((l >> 16) & 0xFF);
                    buf[i * 6 + 1] = (byte)((l >> 8) & 0xFF);
                    buf[i * 6 + 2] = (byte)(l & 0xFF);
                    buf[i * 6 + 3] = (byte)((r >> 16) & 0xFF);
                    buf[i * 6 + 4] = (byte)((r >> 8) & 0xFF);
                    buf[i * 6 + 5] = (byte)(r & 0xFF);
                }
                _stream!.Write(buf);
                break;
            }
            case Format.Flac24:
            {
                var md5Bytes = new byte[frames * 6];
                for (int i = 0; i < frames; i++)
                {
                    int l = Dither.Sample24(left[offset + i]);
                    int r = Dither.Sample24(right[offset + i]);
                    _flacPendingL.Add(l);
                    _flacPendingR.Add(r);
                    md5Bytes[i * 6 + 0] = (byte)(l & 0xFF);
                    md5Bytes[i * 6 + 1] = (byte)((l >> 8) & 0xFF);
                    md5Bytes[i * 6 + 2] = (byte)((l >> 16) & 0xFF);
                    md5Bytes[i * 6 + 3] = (byte)(r & 0xFF);
                    md5Bytes[i * 6 + 4] = (byte)((r >> 8) & 0xFF);
                    md5Bytes[i * 6 + 5] = (byte)((r >> 16) & 0xFF);
                }
                _flacMd5!.AppendData(md5Bytes);
                while (_flacPendingL.Count >= FlacBlockSize)
                    FlushFlacFrame(FlacBlockSize);
                break;
            }
            case Format.Aac:
            {
                for (int i = 0; i < frames; i++)
                {
                    _aacBuffer!.Add(left[offset + i]);
                    _aacBuffer.Add(right[offset + i]);
                }
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_format == Format.Aac && _aacBuffer is not null)
            {
                Engine.EngineApi.EncodeAac(_path, _aacBuffer.ToArray(), (int)_totalFrames, _sampleRate, 256_000);
                return;
            }
            if (_stream is null) return;
            switch (_format)
            {
                case Format.Wav16:
                case Format.Wav24:
                    FinalizeWav();
                    break;
                case Format.Aiff16:
                case Format.Aiff24:
                    FinalizeAiff();
                    break;
                case Format.Flac24:
                    if (_flacPendingL.Count > 0) FlushFlacFrame(_flacPendingL.Count);
                    FinalizeFlac();
                    break;
            }
        }
        finally
        {
            _stream?.Dispose();
            _flacMd5?.Dispose();
        }
    }

    private void FinalizeWav()
    {
        int bps = _format == Format.Wav16 ? 16 : 24;
        int blockAlign = 2 * (bps / 8);
        uint dataBytes = (uint)Math.Min(uint.MaxValue - 36, _totalFrames * blockAlign);
        var hdr = new byte[44];
        Encoding.ASCII.GetBytes("RIFF", hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(4, 4), 36 + dataBytes);
        Encoding.ASCII.GetBytes("WAVEfmt ", hdr.AsSpan(8, 8));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(22, 2), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(24, 4), (uint)_sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(28, 4), (uint)(_sampleRate * blockAlign));
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(32, 2), (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(34, 2), (ushort)bps);
        Encoding.ASCII.GetBytes("data", hdr.AsSpan(36, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(40, 4), dataBytes);
        _stream!.Seek(0, SeekOrigin.Begin);
        _stream.Write(hdr);
    }

    private void FinalizeAiff()
    {
        int bps = _format == Format.Aiff16 ? 16 : 24;
        uint dataBytes = (uint)(_totalFrames * 2 * (bps / 8));
        if ((dataBytes & 1) != 0) { _stream!.WriteByte(0); }
        uint formSize = 4 + 26 + 8 + 8 + dataBytes + (dataBytes & 1);
        var hdr = new byte[54];
        Encoding.ASCII.GetBytes("FORM", hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(4, 4), formSize);
        Encoding.ASCII.GetBytes("AIFFCOMM", hdr.AsSpan(8, 8));
        BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(16, 4), 18);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(20, 2), 2);
        BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(22, 4), (uint)_totalFrames);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(26, 2), (ushort)bps);
        WriteExtended80(hdr.AsSpan(28, 10), _sampleRate);
        Encoding.ASCII.GetBytes("SSND", hdr.AsSpan(38, 4));
        BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(42, 4), dataBytes + 8);
        // offset = 0, blockSize = 0 (bytes 46..53 already zero)
        _stream!.Seek(0, SeekOrigin.Begin);
        _stream.Write(hdr);
    }

    private static void WriteExtended80(Span<byte> dst, double value)
    {
        if (value <= 0) { dst.Clear(); return; }
        int exp = (int)Math.Floor(Math.Log2(value));
        double norm = value / Math.Pow(2.0, exp);
        ulong mantissa = (ulong)Math.Round(norm * (1UL << 63));
        ushort biasedExp = (ushort)(exp + 16383);
        BinaryPrimitives.WriteUInt16BigEndian(dst[..2], biasedExp);
        BinaryPrimitives.WriteUInt64BigEndian(dst[2..10], mantissa);
    }

    // Standard-compliant 24-bit stereo FLAC encoder (verbatim subframes, valid CRC-8, CRC-16, and MD5)
    private void FlushFlacFrame(int n)
    {
        using var ms = new MemoryStream(n * 6 + 64);
        // Sync code (14 bits: 0x3FFE), reserved (0), blocking strategy (0 = fixed)
        ms.WriteByte(0xFF);
        ms.WriteByte(0xF8);
        // Block size code (0x0C = 4096 or 0x07 = 16-bit explicit) | sample rate code (9=44.1k, 10=48k, else 0x0D)
        byte bsCode = n == 4096 ? (byte)0x0C : (byte)0x07;
        byte srCode = _sampleRate == 44100 ? (byte)0x09 : (_sampleRate == 48000 ? (byte)0x0A : (byte)0x0C);
        ms.WriteByte((byte)((bsCode << 4) | srCode));
        // Channel assignment = 1 (left/right independent stereo), sample size = 6 (24-bit), reserved = 0
        ms.WriteByte((1 << 4) | (6 << 1));
        WriteFlacUtf8(ms, (ulong)_flacFrameNum++);
        if (bsCode == 0x07)
        {
            ms.WriteByte((byte)(((n - 1) >> 8) & 0xFF));
            ms.WriteByte((byte)((n - 1) & 0xFF));
        }
        if (srCode == 0x0C)
        {
            int khz = _sampleRate / 1000;
            ms.WriteByte((byte)khz);
        }
        byte crc8 = FlacCrc8(ms.GetBuffer(), (int)ms.Length);
        ms.WriteByte(crc8);

        // Two verbatim subframes (0x02 = 0-pad | type 000001 verbatim | 0 wasted bits)
        ms.WriteByte(0x02);
        for (int i = 0; i < n; i++)
        {
            int v = _flacPendingL[i];
            ms.WriteByte((byte)((v >> 16) & 0xFF));
            ms.WriteByte((byte)((v >> 8) & 0xFF));
            ms.WriteByte((byte)(v & 0xFF));
        }
        ms.WriteByte(0x02);
        for (int i = 0; i < n; i++)
        {
            int v = _flacPendingR[i];
            ms.WriteByte((byte)((v >> 16) & 0xFF));
            ms.WriteByte((byte)((v >> 8) & 0xFF));
            ms.WriteByte((byte)(v & 0xFF));
        }

        ushort crc16 = FlacCrc16(ms.GetBuffer(), (int)ms.Length);
        ms.WriteByte((byte)(crc16 >> 8));
        ms.WriteByte((byte)(crc16 & 0xFF));

        _stream!.Write(ms.GetBuffer(), 0, (int)ms.Length);
        _flacPendingL.RemoveRange(0, n);
        _flacPendingR.RemoveRange(0, n);
    }

    private void FinalizeFlac()
    {
        var md5 = _flacMd5!.GetHashAndReset();
        var block = new byte[38];
        // Metadata header: last-metadata-block flag (0x80) | STREAMINFO (0), length = 34
        block[0] = 0x80;
        block[1] = 0x00;
        block[2] = 0x00;
        block[3] = 34;
        // min/max block size
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(4, 2), FlacBlockSize);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(6, 2), FlacBlockSize);
        // min/max frame size (0 = unknown)
        // 20-bit sample rate | 3-bit (channels-1) | 5-bit (bps-1) | 36-bit total samples
        ulong sr = (ulong)_sampleRate;
        ulong ch = 1;    // 2 - 1
        ulong bps = 23;  // 24 - 1
        ulong tot = (ulong)_totalFrames;
        ulong packed = (sr << 44) | (ch << 41) | (bps << 36) | (tot & 0xFFFFFFFFFUL);
        BinaryPrimitives.WriteUInt64BigEndian(block.AsSpan(14, 8), packed);
        Array.Copy(md5, 0, block, 22, 16);
        _stream!.Seek(4, SeekOrigin.Begin);
        _stream.Write(block);
    }

    private static void WriteFlacUtf8(Stream s, ulong v)
    {
        if (v < 0x80) { s.WriteByte((byte)v); return; }
        int len = v < 0x800 ? 2 : (v < 0x10000 ? 3 : (v < 0x200000 ? 4 : 5));
        byte firstMask = (byte)(0xFF << (8 - len));
        s.WriteByte((byte)(firstMask | (v >> (6 * (len - 1)))));
        for (int i = len - 2; i >= 0; i--)
            s.WriteByte((byte)(0x80 | ((v >> (6 * i)) & 0x3F)));
    }

    private static byte FlacCrc8(byte[] data, int len)
    {
        byte crc = 0;
        for (int i = 0; i < len; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x80) != 0 ? (byte)((crc << 1) ^ 0x07) : (byte)(crc << 1);
        }
        return crc;
    }

    private static ushort FlacCrc16(byte[] data, int len)
    {
        ushort crc = 0;
        for (int i = 0; i < len; i++)
        {
            crc ^= (ushort)(data[i] << 8);
            for (int b = 0; b < 8; b++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x8005) : (ushort)(crc << 1);
        }
        return crc;
    }
}
