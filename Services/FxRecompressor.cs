using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Recompressor for Xplorer/Xploder FX packed cheat blocks.
/// Implements fixed 14-bit LZW encoding and bitpacking compatible with FxTokenDecoder.
/// </summary>
public static class FxRecompressor
{
    public readonly struct FxVariant
    {
        public FxVariant(int offset, int compressedEnd, bool msbFirstBits, bool swapBytesInWord, bool resetOnDictFull, int streamLength = 0)
        {
            StreamLength = streamLength;
            Offset = offset;
            CompressedEnd = compressedEnd;
            MsbFirstBits = msbFirstBits;
            SwapBytesInWord = swapBytesInWord;
            ResetOnDictFull = resetOnDictFull;
        }

        public int Offset { get; }
        public int CompressedEnd { get; }
        public bool MsbFirstBits { get; }
        public bool SwapBytesInWord { get; }
        public bool ResetOnDictFull { get; }

        /// <summary>
        /// Length of the stream: up to and including end code 3FFF, plus the 00 byte after it
        /// (what the header at Offset-8 calls the compressed size). 0 when no end code was found.
        /// </summary>
        public int StreamLength { get; }

        /// <summary>Exclusive end of the original stream in the ROM.</summary>
        public int StreamEnd => StreamLength > 0 ? Offset + StreamLength : CompressedEnd + 1;
    }

    // The cartridge writes a shorter list over a longer one without erasing it, so a few bytes
    // of an old stream end can sit between the stream and the 0xFF area.
    private const int MaxLeftoverBytes = 32;
    private const int MinFreeRun = 256;

    /// <summary>
    /// Bytes from the stream start that a new stream may use: the old stream plus the 0xFF area
    /// right after it (across short leftovers of an older stream). Anything beyond is other data
    /// and is never touched.
    /// </summary>
    public static int GetCapacity(byte[] rom, FxVariant variant)
    {
        int end = Math.Min(rom.Length, variant.StreamEnd);
        while (true)
        {
            while (end < rom.Length && rom[end] == 0xFF)
                end++;
            if (end >= rom.Length)
                break;

            // Leftover bytes: continue only if a long 0xFF run starts shortly after them.
            int next = -1;
            for (int j = end + 1; j <= end + MaxLeftoverBytes && j < rom.Length; j++)
            {
                if (rom[j] == 0xFF && FfRunLength(rom, j) >= MinFreeRun)
                {
                    next = j;
                    break;
                }
            }
            if (next < 0)
                break;
            end = next;
        }
        return Math.Max(0, end - variant.Offset);
    }

    private static int FfRunLength(byte[] rom, int start)
    {
        int i = start;
        while (i < rom.Length && rom[i] == 0xFF && i - start < MinFreeRun)
            i++;
        return i - start;
    }

    /// <summary>
    /// Header in front of the stream: compressed size (u32 LE, including the 00 byte after the
    /// end code), then decoded size (u32 LE). Only rewritten when it looks like such a header.
    /// </summary>
    private static bool HasHeader(byte[] rom, FxVariant variant)
    {
        int h = variant.Offset - 8;
        if (h < 0) return false;
        uint cs = BitConverter.ToUInt32(rom, h);
        uint ds = BitConverter.ToUInt32(rom, h + 4);
        return cs > 0 && cs <= rom.Length && ds > 0 && ds <= 0x100000;
    }

    /// <summary>
    /// Writes a packed stream (from <see cref="Recompress"/>) into a copy of the ROM: the header
    /// gets the new sizes, and only the rest of the old stream is filled with 0xFF.
    /// </summary>
    public static byte[] WriteStream(byte[] originalRom, FxVariant variant, byte[] packed, int decodedLength)
    {
        int capacity = GetCapacity(originalRom, variant);
        if (packed.Length > capacity)
            throw new InvalidOperationException(
                $"Compressed stream too large ({packed.Length:N0} bytes) for the available space ({capacity:N0} bytes)." +
                "\r\n\r\nRemove some cheats and try again.");

        var outRom = (byte[])originalRom.Clone();
        int start = variant.Offset;
        int oldEnd = Math.Min(outRom.Length, variant.StreamEnd);

        // Same codes as before: keep the old bytes (one ROM has FF instead of 00 after the end code).
        bool unchanged = oldEnd - start == packed.Length
            && outRom.AsSpan(start, packed.Length - 1).SequenceEqual(packed.AsSpan(0, packed.Length - 1));
        if (!unchanged)
        {
            for (int i = start + packed.Length; i < oldEnd; i++)
                outRom[i] = 0xFF;
            Buffer.BlockCopy(packed, 0, outRom, start, packed.Length);
        }

        if (HasHeader(originalRom, variant))
        {
            BitConverter.TryWriteBytes(outRom.AsSpan(start - 8, 4), (uint)packed.Length);
            BitConverter.TryWriteBytes(outRom.AsSpan(start - 4, 4), (uint)decodedLength);
        }

        return outRom;
    }

    public static bool TryLoadVariantFile(string path, out FxVariant variant, out string error)
    {
        variant = default;
        error = "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "File not found: " + path;
            return false;
        }

        int offset = -1;
        int end = -1;
        bool? msb = null;
        bool? swap = null;
        bool? reset = null;

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line.Substring(0, eq).Trim();
            string val = line.Substring(eq + 1).Trim();

            if (key.Equals("Offset", StringComparison.OrdinalIgnoreCase))
                offset = ParseHexInt(val);
            else if (key.Equals("CompressedEnd", StringComparison.OrdinalIgnoreCase))
                end = ParseHexInt(val);
            else if (key.Equals("MsbFirstBits", StringComparison.OrdinalIgnoreCase))
                msb = ParseBool(val);
            else if (key.Equals("SwapBytesInWord", StringComparison.OrdinalIgnoreCase))
                swap = ParseBool(val);
            else if (key.Equals("ResetOnDictFull", StringComparison.OrdinalIgnoreCase))
                reset = ParseBool(val);
        }

        if (offset < 0 || end < 0)
        {
            error = "Offset/CompressedEnd missing in decoded_variant.txt";
            return false;
        }
        if (msb is null || swap is null || reset is null)
        {
            error = "Variant flags missing in decoded_variant.txt";
            return false;
        }

        variant = new FxVariant(offset, end, msb.Value, swap.Value, reset.Value);
        return true;
    }

    private static int ParseHexInt(string s)
    {
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            s = s.Substring(2);
        if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
            return -1;
        return v;
    }

    private static bool ParseBool(string s)
    {
        if (bool.TryParse(s, out var b)) return b;
        if (s == "1") return true;
        if (s == "0") return false;
        return false;
    }

    public static byte[] Recompress(byte[] decodedPayload, FxVariant variant)
    {
        if (decodedPayload == null) throw new ArgumentNullException(nameof(decodedPayload));
        var codes = LzwEncode14(decodedPayload, variant.ResetOnDictFull);
        codes.Add(FxDecompressor.EndCode);
        var packed = Pack14BitCodes(codes, variant.MsbFirstBits, variant.SwapBytesInWord);
        // The cartridge writes one 00 byte after the end code and counts it in the header.
        var result = new byte[packed.Length + 1];
        Buffer.BlockCopy(packed, 0, result, 0, packed.Length);
        return result;
    }

    private static List<int> LzwEncode14(byte[] data, bool resetOnFull)
    {
        // Fixed-width 14-bit LZW.
        // Dictionary starts with 0..255.
        // Next codes from 256..3FFE; 3FFF is the end code.
        const int MaxCode = FxDecompressor.LastDictCode;

        var dict = new Dictionary<(int prefix, byte b), int>(capacity: 32768);
        int nextCode = 256;

        var outCodes = new List<int>(data.Length);
        if (data.Length == 0) return outCodes;

        int w = data[0];
        for (int i = 1; i < data.Length; i++)
        {
            byte k = data[i];
            if (dict.TryGetValue((w, k), out int wk))
            {
                w = wk;
                continue;
            }

            outCodes.Add(w);

            if (nextCode <= MaxCode)
            {
                dict[(w, k)] = nextCode++;
            }
            else if (resetOnFull)
            {
                dict.Clear();
                nextCode = 256;
            }

            w = k;
        }

        outCodes.Add(w);
        return outCodes;
    }

    private static byte[] Pack14BitCodes(List<int> codes, bool msbFirst, bool swapBytesInWord)
    {
        // Inverse of Read14Codes from decoder.
        var outBytes = new List<byte>((codes.Count * 14 + 7) / 8 + 8);

        int bitBuf = 0;
        int bitCount = 0;

        void FlushWordIfNeeded()
        {
            if (!swapBytesInWord) return;
            // When swapping, output is expected to be in swapped 16-bit words.
            // We implement this by swapping each pair of bytes after writing.
            int n = outBytes.Count;
            if (n >= 2 && (n % 2 == 0))
            {
                byte a = outBytes[n - 2];
                outBytes[n - 2] = outBytes[n - 1];
                outBytes[n - 1] = a;
            }
        }

        if (msbFirst)
        {
            foreach (var c in codes)
            {
                int code = c & 0x3FFF;
                bitBuf = (bitBuf << 14) | code;
                bitCount += 14;

                while (bitCount >= 8)
                {
                    int shift = bitCount - 8;
                    byte b = (byte)((bitBuf >> shift) & 0xFF);
                    outBytes.Add(b);
                    bitCount -= 8;
                    bitBuf &= (1 << bitCount) - 1;
                    FlushWordIfNeeded();
                }
            }
            if (bitCount > 0)
            {
                byte b = (byte)((bitBuf << (8 - bitCount)) & 0xFF);
                outBytes.Add(b);
                FlushWordIfNeeded();
            }
        }
        else
        {
            foreach (var c in codes)
            {
                int code = c & 0x3FFF;
                bitBuf |= (code << bitCount);
                bitCount += 14;

                while (bitCount >= 8)
                {
                    byte b = (byte)(bitBuf & 0xFF);
                    outBytes.Add(b);
                    bitBuf >>= 8;
                    bitCount -= 8;
                    FlushWordIfNeeded();
                }
            }
            if (bitCount > 0)
            {
                outBytes.Add((byte)(bitBuf & 0xFF));
                FlushWordIfNeeded();
            }
        }

        return outBytes.ToArray();
    }
}
