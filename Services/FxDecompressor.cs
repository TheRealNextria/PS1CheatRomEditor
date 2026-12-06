using System.Text;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Decompresses the 14-bit LZW cheat list of Xplorer/Xploder FX ROMs (formerly the separate
/// FxTokenDecoder.exe). The bit order, byte swap and dictionary-full behaviour are not stored
/// in the ROM, so every combination is tried and the most text-like result wins.
/// The returned <see cref="FxRecompressor.FxVariant"/> feeds <see cref="FxRecompressor.Recompress"/>.
/// </summary>
public static class FxDecompressor
{
    private const int CodeBits = 14;

    /// <summary>Code that ends the stream; the dictionary only uses 256..3FFE.</summary>
    public const int EndCode = 0x3FFF;
    public const int LastDictCode = EndCode - 1;

    /// <summary>Same limit FxTokenDecoder.exe was always called with.</summary>
    public const int DefaultMaxCodes = 200000;

    public static bool TryDecompress(byte[] rom, int offset, out byte[] decoded, out FxRecompressor.FxVariant variant, out string error, int maxCodes = DefaultMaxCodes)
    {
        decoded = Array.Empty<byte>();
        variant = default;
        error = "";

        if (offset < 0 || offset >= rom.Length)
        {
            error = $"Offset 0x{offset:X} valt buiten de ROM.";
            return false;
        }

        // The stream ends with code 3FFF, so it is read up to the last non-FF byte at most
        // (FF fill also reads as 3FFF). `end` is inclusive (as FxTokenDecoder wrote it).
        int end = rom.Length - 1;
        while (end >= offset && rom[end] == 0xFF)
            end--;
        if (end < offset)
        {
            error = "Het gecomprimeerde gebied bestaat alleen uit 0xFF-opvulling.";
            return false;
        }

        var slice = rom.AsSpan(offset, end - offset + 1).ToArray();

        byte[]? best = null;
        long bestScore = long.MinValue;
        (bool Msb, bool Swap, bool Reset) bestVariant = default;
        int bestStreamLength = 0;

        foreach (bool msb in new[] { false, true })
        foreach (bool swap in new[] { false, true })
        foreach (bool reset in new[] { false, true })
        {
            var codes = Read14Codes(slice, msb, swap, maxCodes);
            var output = LzwDecode(codes, reset, out int endIndex);
            long score = ScoreDecoded(output);
            if (score > bestScore)
            {
                bestScore = score;
                best = output;
                bestVariant = (msb, swap, reset);
                // Bytes up to and including the end code, plus the 00 byte the cartridge writes
                // after it (the header's compressed size counts that byte too).
                bestStreamLength = endIndex >= 0 ? ((endIndex + 1) * CodeBits + 7) / 8 + 1 : 0;
            }
        }

        if (best == null || best.Length == 0)
        {
            error = "Geen enkele LZW-variant gaf uitvoer.";
            return false;
        }

        decoded = best;
        variant = new FxRecompressor.FxVariant(offset, end, bestVariant.Msb, bestVariant.Swap, bestVariant.Reset, bestStreamLength);
        return true;
    }

    private static ushort[] Read14Codes(byte[] data, bool msbFirstBits, bool swapWordBytes, int maxCodes)
    {
        byte[] b = data;
        if (swapWordBytes)
        {
            b = (byte[])data.Clone();
            for (int i = 0; i + 1 < b.Length; i += 2)
                (b[i], b[i + 1]) = (b[i + 1], b[i]);
        }

        int totalBits = b.Length * 8;
        int bitPos = 0;
        var codes = new List<ushort>(Math.Max(1024, Math.Min(70000, totalBits / CodeBits)));

        while (bitPos + CodeBits <= totalBits)
        {
            int val = 0;
            for (int i = 0; i < CodeBits; i++, bitPos++)
            {
                int byteIndex = bitPos >> 3;
                int bitIndex = bitPos & 7;
                if (msbFirstBits)
                    val = (val << 1) | ((b[byteIndex] >> (7 - bitIndex)) & 1);
                else
                    val |= ((b[byteIndex] >> bitIndex) & 1) << i;
            }

            codes.Add((ushort)val);
            if (maxCodes > 0 && codes.Count >= maxCodes)
                break;
        }

        return codes.ToArray();
    }

    /// <param name="endIndex">Index of the end code in <paramref name="codes"/>, or -1 if none.</param>
    private static byte[] LzwDecode(ushort[] codes, bool resetOnFull, out int endIndex)
    {
        endIndex = -1;
        var dict = new Dictionary<int, byte[]>(EndCode);
        void ResetDict()
        {
            dict.Clear();
            for (int i = 0; i < 256; i++)
                dict[i] = new[] { (byte)i };
        }
        ResetDict();

        int nextCode = 256;
        using var ms = new MemoryStream(codes.Length * 2);
        byte[]? prev = null;

        for (int ci = 0; ci < codes.Length; ci++)
        {
            ushort c = codes[ci];
            if (c == EndCode)
            {
                endIndex = ci;
                break;
            }

            if (!dict.TryGetValue(c, out var entry))
            {
                if (c == nextCode && prev is { Length: > 0 })
                    entry = Concat(prev, prev[0]); // KwKwK case
                else
                    break; // invalid stream for this variant
            }

            ms.Write(entry, 0, entry.Length);

            if (prev != null)
            {
                if (nextCode <= LastDictCode)
                {
                    dict[nextCode++] = Concat(prev, entry[0]);
                }
                else if (resetOnFull)
                {
                    ResetDict();
                    nextCode = 256;
                    prev = null;
                    continue;
                }
                // else: the dictionary stays frozen once full
            }

            prev = entry;
        }

        return ms.ToArray();
    }

    private static byte[] Concat(byte[] prefix, byte next)
    {
        var res = new byte[prefix.Length + 1];
        Buffer.BlockCopy(prefix, 0, res, 0, prefix.Length);
        res[^1] = next;
        return res;
    }

    // Rewards printable text and NUL separators; the wrong variants decode to noise.
    private static long ScoreDecoded(byte[] decoded)
    {
        long printable = 0, zeros = 0, newlines = 0;
        foreach (byte b in decoded)
        {
            if (b == 0) zeros++;
            if (b == 10 || b == 13) newlines++;
            if ((b >= 32 && b <= 126) || b == 9) printable++;
        }

        long bonus = 0;
        string head = Encoding.ASCII.GetString(decoded, 0, Math.Min(256, decoded.Length));
        if (head.Contains("Street", StringComparison.OrdinalIgnoreCase)) bonus += 2000;
        if (head.Contains("A-Train", StringComparison.OrdinalIgnoreCase)) bonus += 2000;
        if (head.Contains("Ace", StringComparison.OrdinalIgnoreCase)) bonus += 500;

        return printable * 3 + zeros * 2 + newlines + bonus;
    }
}
