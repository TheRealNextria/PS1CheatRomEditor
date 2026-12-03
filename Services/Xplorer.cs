using System;
using System.Text;
using System.Linq;
using System.Runtime.CompilerServices;
using XplorerCheatEditorWinForms.Models;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Xplorer / Xploder / X-Terminator cheat database (uncompressed, or the decoded FX block).
///
/// Layout:
///   game : title\0, cheatCount (byte)
///   cheat: name\0,  lineCount (byte), lineCount x [address u32 BE, value u16 BE]
///
/// Names and titles use single-byte word tokens from the firmware's table
/// (0x01 "Infinite", 0x02 "Unlimited", 0x03 " Lives", 0x04 "Player", 0x05 " Energy",
/// 0x06 " Time", 0x07 "Money"); e.g. 02 20 07 = "Unlimited Money".
/// Other text is Latin-1 (German/Spanish ROMs) with Shift-JIS button symbols such as
/// 81 A0 = "□", or Shift-JIS throughout for the Japanese X-Terminator ROMs.
/// </summary>
public sealed class Xplorer : IRomFormat
{
    public string FormatId => "xplorer_pro_2.19_256kb";

    /// <summary>
    /// Optional manual override for cheat block start, used by the UI for experimentation.
    /// When set and within the ROM length, this takes precedence over the hard-coded offset.
    /// </summary>
    public static int? ManualCheatBlockStart { get; set; }

    private static readonly ConditionalWeakTable<CheatEntry, byte[]> s_rawCheatRecords = new();
    private static readonly ConditionalWeakTable<GameEntry, byte[]> s_rawGameTitles = new();
    private static readonly ConditionalWeakTable<RomDocument, object> s_japaneseDocs = new();

    private static readonly (byte Token, string Text)[] s_tokens =
    {
        (0x01, "Infinite"),
        (0x02, "Unlimited"),
        (0x03, " Lives"),
        (0x04, "Player"),
        (0x05, " Energy"),
        (0x06, " Time"),
        (0x07, "Money"),
    };

    private static readonly (byte Token, string Text)[] s_tokensLongestFirst =
        s_tokens.OrderByDescending(t => t.Text.Length).ToArray();

    private static Encoding ShiftJis => Encoding.GetEncoding(932,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    public bool TryProbe(byte[] rom, out string reason)
    {
        reason = "";

        // If the UI (or JSON) has provided a manual cheat block start,
        // and it is within bounds, treat this ROM as supported regardless of size.
        if (ManualCheatBlockStart.HasValue)
        {
            int manual = ManualCheatBlockStart.Value;
            if (manual >= 0 && manual < rom.Length)
            {
                reason = $"Matched Xplorer/Xploder-style cheat database via manual override at 0x{manual:X}.";
                return true;
            }
        }

        // Be permissive on ROM size: different Xplorer/Xploder dumps can be 128KB, 256KB, 384KB,
        // 512KB, or other sizes depending on the cartridge / dump method. We do not hard-lock by size.
        if (rom == null || rom.Length < 0x1000)
        {
            reason = "ROM is too small to contain a valid cheat database.";
            return false;
        }

        if (!TryFindCheatBlockStart(rom, out var start))
        {
            reason = "Could not locate the cheat database marker.";
            return false;
        }

        reason = $"Matched Xplorer/Xploder-style cheat database (start=0x{start:X}).";
        return true;
    }

    public RomDocument Parse(string sourcePath, byte[] rom)
    {
        var doc = new RomDocument
        {
            FormatId = FormatId,
            SourcePath = sourcePath,
            RomBytes = rom,
        };

        if (!TryFindCheatBlockStart(rom, out int start))
            throw new InvalidOperationException("Could not locate cheat database.");

        doc.CheatBlockOffset = start;

        // Parse sequentially and stop at the first structurally-invalid entry; anything after
        // the last complete game is not part of the list. The 0xFF fill only tells where no
        // new game can start: a record may itself end in FF bytes (e.g. a last value of FFFF)
        // that run straight into the fill, so records are read up to the end of the ROM.
        int endCandidate = FindCheatBlockEnd(rom, start);
        int p = start;
        int lastGood = start;
        int safety = 0;
        var gameStarts = new List<int>();

        while (p < endCandidate && safety++ < 200000)
        {
            // Skip padding before the first game only: games follow each other directly, so a
            // 00/FF byte where the next title should start means the list has ended (decoded FX
            // blocks can carry leftover bytes after it that look like short records).
            if (doc.Games.Count == 0)
                while (p < endCandidate && (rom[p] == 0x00 || rom[p] == 0xFF)) p++;
            if (p >= endCandidate || rom[p] == 0x00 || rom[p] == 0xFF) break;

            int gameStart = p;
            int q = p;
            if (!TryReadName(rom, ref q, rom.Length, out var titleRaw))
                break;
            if (q >= rom.Length)
                break;

            int cheatCount = rom[q++];
            var game = new GameEntry();
            AddOrUpdateGameTitleRaw(game, titleRaw);

            bool ok = true;
            for (int ci = 0; ci < cheatCount; ci++)
            {
                int cheatStart = q;
                if (!TryParseCheatEntry(rom, ref q, rom.Length, japanese: false, out var cheat))
                {
                    ok = false;
                    break;
                }
                AddOrUpdateCheatRaw(cheat, rom.AsSpan(cheatStart, q - cheatStart).ToArray());
                game.Cheats.Add(cheat);
            }

            // A game whose declared cheats cannot be read means the list has ended.
            if (!ok)
                break;

            doc.Games.Add(game);
            gameStarts.Add(gameStart);
            lastGood = q;
            p = q;

            if (p <= gameStart)
                break;
        }

        // Title-only entries (no cheats) are info lines at the top of the list; at the very end
        // they are leftover bytes (seen after decoded FX blocks). Leave those to the preserved tail.
        while (doc.Games.Count > 0 && doc.Games[^1].Cheats.Count == 0)
        {
            doc.Games.RemoveAt(doc.Games.Count - 1);
            lastGood = gameStarts[^1];
            gameStarts.RemoveAt(gameStarts.Count - 1);
        }

        doc.CheatBlockEndOffset = Math.Max(lastGood, start);

        // Decide the text encoding for this ROM, then decode all titles and names with it.
        bool japanese = LooksJapanese(doc);
        if (japanese)
            s_japaneseDocs.AddOrUpdate(doc, new object());

        foreach (var game in doc.Games)
        {
            s_rawGameTitles.TryGetValue(game, out var titleRaw);
            game.Title = DecodeName(titleRaw ?? Array.Empty<byte>(), japanese);
            foreach (var cheat in game.Cheats)
                cheat.Name = DecodeName(cheat.NameRaw ?? Array.Empty<byte>(), japanese);
        }

        return doc;
    }

    public byte[] Build(RomDocument doc) => Build(doc, forceDecoded: false);

    /// <summary>
    /// Rebuilds only the records (no padding) of a decoded FX block, for recompression.
    /// The result can end in FF bytes that are real data (e.g. a last value of FFFF).
    /// </summary>
    public byte[] BuildDecodedPayload(RomDocument doc) => Build(doc, forceDecoded: true);

    private byte[] Build(RomDocument doc, bool forceDecoded)
    {
        // NOTE: This builder is used in two ways:
        // 1) Normal (uncompressed) ROMs: rebuild the cheat block into a ROM-sized buffer.
        // 2) FX/compressed ROMs: MainForm rebuilds the *decoded* (decompressed) payload by passing a RomDocument
        //    where the cheat block spans the entire decoded buffer (start=0, end≈len). In that mode the decoded
        //    payload may grow, so we must NOT cap output to the original decoded buffer length.
        var src = doc.RomBytes;
        int start = doc.CheatBlockOffset;
        bool japanese = s_japaneseDocs.TryGetValue(doc, out _);

        int end = Math.Clamp(doc.CheatBlockEndOffset, 0, src.Length);
        int tailPad = GetImmediatePaddingLength(src, end);
        bool decodedOnly = forceDecoded || start == 0 && ((end + tailPad >= src.Length) || (src.Length - end <= 1024));
        var rom = decodedOnly ? src : (byte[])src.Clone();

        int capacityEnd = 0;
        int capacity = int.MaxValue;
        if (!decodedOnly)
        {
            int paddingLength = GetImmediatePaddingLength(rom, doc.CheatBlockEndOffset);
            capacityEnd = doc.CheatBlockEndOffset + paddingLength;
            capacity = capacityEnd - start;
            if (capacity < 0)
                throw new InvalidOperationException("Invalid Xplorer cheat block capacity.");
        }

        var buf = decodedOnly ? new List<byte>(src.Length + 1024) : new List<byte>(capacity);

        var existingGames = doc.Games
            .Where(g => !string.IsNullOrEmpty(g.Title) && HasStoredRawGameTitle(g))
            .ToList();

        var newGames = doc.Games
            .Where(g => !string.IsNullOrEmpty(g.Title) && !HasStoredRawGameTitle(g))
            .ToList();

        var orderedGames = new List<GameEntry>(existingGames);

        foreach (var newGame in newGames)
        {
            int insertIndex = orderedGames.FindIndex(g =>
                string.Compare(newGame.Title ?? string.Empty, g.Title ?? string.Empty, StringComparison.OrdinalIgnoreCase) < 0);

            if (insertIndex < 0)
                orderedGames.Add(newGame);
            else
                orderedGames.Insert(insertIndex, newGame);
        }

        foreach (var g in orderedGames)
        {
            if (RawGameTitleMatches(g, japanese, out var rawTitle))
                buf.AddRange(rawTitle);
            else
                buf.AddRange(EncodeName(g.Title ?? string.Empty, japanese));
            buf.Add(0x00);

            var existingCheats = g.Cheats
                .Where(c => HasStoredRawCheatRecord(c))
                .ToList();

            var newCheats = g.Cheats
                .Where(c => !HasStoredRawCheatRecord(c))
                .ToList();

            var cheats = new List<CheatEntry>(existingCheats);

            foreach (var newCheat in newCheats)
            {
                int insertIndex = cheats.FindIndex(c =>
                    string.Compare(newCheat.Name ?? string.Empty, c.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase) < 0);

                if (insertIndex < 0)
                    cheats.Add(newCheat);
                else
                    cheats.Insert(insertIndex, newCheat);
            }
            if (cheats.Count > 255)
                throw new InvalidOperationException($"Game '{g.Title}' has too many cheats ({cheats.Count}).");

            buf.Add((byte)cheats.Count);

            foreach (var c in cheats)
            {
                if (RawCheatRecordMatches(c, japanese, out var rawRecord))
                {
                    buf.AddRange(rawRecord);
                    continue;
                }

                string cheatName = c.Name ?? string.Empty;
                if (c.NameRaw != null && string.Equals(cheatName, DecodeName(c.NameRaw, japanese), StringComparison.Ordinal))
                    buf.AddRange(c.NameRaw);
                else
                    buf.AddRange(EncodeName(cheatName, japanese));
                buf.Add(0x00);

                var lines = c.IsNoCodeNote ? new List<CodeLine>() : c.Lines;
                if (lines.Count > 255)
                    throw new InvalidOperationException($"Cheat '{cheatName}' has too many lines ({lines.Count}).");
                buf.Add((byte)lines.Count);

                foreach (var line in lines)
                {
                    buf.Add((byte)(line.Address >> 24));
                    buf.Add((byte)(line.Address >> 16));
                    buf.Add((byte)(line.Address >> 8));
                    buf.Add((byte)line.Address);
                    buf.Add((byte)(line.Value >> 8));
                    buf.Add((byte)line.Value);
                }
            }
        }
        if (decodedOnly)
            return buf.ToArray();

        if (buf.Count > capacity)
            throw new InvalidOperationException($"Cheat database grew too large ({buf.Count} bytes) for available space ({capacity} bytes).");

        for (int i = start; i < capacityEnd; i++)
            rom[i] = 0xFF;

        buf.CopyTo(rom, start);
        return rom;
    }

    // ---------------------------------------------------------------- locating the list

    private static bool TryFindCheatBlockStart(byte[] rom, out int start)
    {
        // Allow manual override from the UI for experimentation.
        if (ManualCheatBlockStart.HasValue)
        {
            int candidate = ManualCheatBlockStart.Value;
            if (candidate >= 0 && candidate < rom.Length)
            {
                start = candidate;
                return true;
            }
        }

        start = 0;
        if (rom == null || rom.Length < 16)
            return false;

        // Known good fixed offset for common 256KB Xplorer Pro 2.19 dumps.
        if (rom.Length == 256 * 1024)
        {
            int fixedStart = 0x2AFFF;
            if (LooksLikeCheatBlockAt(rom, fixedStart))
            {
                start = fixedStart;
                return true;
            }
        }

        // Universal fallback: scan the ROM for the first plausible cheat block.
        for (int i = 0; i < rom.Length - 16; i++)
        {
            if (LooksLikeCheatBlockAt(rom, i))
            {
                start = i;
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeCheatBlockAt(byte[] rom, int start)
    {
        if (rom == null || start < 0 || start >= rom.Length - 8)
            return false;

        int p = start;
        while (p < rom.Length && (rom[p] == 0x00 || rom[p] == 0xFF))
            p++;
        if (p >= rom.Length - 8)
            return false;

        if (!TryReadName(rom, ref p, rom.Length, out var titleRaw) || titleRaw.Length < 1)
            return false;
        if (!titleRaw.Any(b => b >= 0x20))
            return false;
        if (p >= rom.Length)
            return false;

        byte cheatCount = rom[p++];
        if (cheatCount == 0 || cheatCount > 64)
            return false;

        int parsed = 0;
        for (int ci = 0; ci < cheatCount && parsed < 2; ci++)
        {
            if (!TryParseCheatEntry(rom, ref p, rom.Length, japanese: false, out var cheat))
                return false;
            if (cheat.NameRaw is not { Length: > 0 } && cheat.Lines.Count == 0)
                return false;
            parsed++;
        }

        return parsed > 0;
    }

    private static int FindCheatBlockEnd(byte[] rom, int start)
    {
        // Empirically, the block ends at a long FF padding run.
        for (int i = start; i < rom.Length; i++)
            if (ByteHelpers.LooksLikePaddingFF(rom, i, minRun: 128))
                return i;
        return rom.Length;
    }

    // ---------------------------------------------------------------- reading records

    // A title or name: non-empty, NUL-terminated, without 0xFF, and with control bytes
    // limited to the word tokens (0x01-0x07) and tab.
    private static bool TryReadName(byte[] rom, ref int p, int end, out byte[] raw)
    {
        raw = Array.Empty<byte>();
        int limit = Math.Min(end, p + 128);
        for (int i = p; i < limit; i++)
        {
            byte b = rom[i];
            if (b == 0x00)
            {
                if (i == p)
                    return false;
                raw = rom.AsSpan(p, i - p).ToArray();
                p = i + 1;
                return true;
            }
            if (b == 0xFF || (b < 0x20 && b > 0x07 && b != 0x09))
                return false;
        }
        return false;
    }

    private static bool TryParseCheatEntry(byte[] rom, ref int p, int end, bool japanese, out CheatEntry cheat)
    {
        cheat = new CheatEntry();
        if (p >= end)
            return false;

        if (!TryReadName(rom, ref p, end, out var nameRaw))
            return false;
        if (p >= end)
            return false;

        int lineCount = rom[p++];
        if (p + lineCount * 6 > end)
            return false;

        cheat.NameRaw = nameRaw;
        cheat.Name = DecodeName(nameRaw, japanese);
        cheat.IsNoCodeNote = lineCount == 0;

        for (int i = 0; i < lineCount; i++)
        {
            uint addr = ByteHelpers.ReadU32BE(rom, p);
            ushort val = ByteHelpers.ReadU16BE(rom, p + 4);
            cheat.Lines.Add(new CodeLine { Address = addr, Value = val });
            p += 6;
        }
        return true;
    }

    // The Japanese ROMs use Shift-JIS for almost every name; the others only have a few
    // accented letters or button symbols.
    private static bool LooksJapanese(RomDocument doc)
    {
        var highBytes = new HashSet<byte>();
        foreach (var game in doc.Games)
        {
            if (s_rawGameTitles.TryGetValue(game, out var t))
                foreach (byte b in t) if (b >= 0x80) highBytes.Add(b);
            foreach (var c in game.Cheats)
                foreach (byte b in c.NameRaw ?? Array.Empty<byte>()) if (b >= 0x80) highBytes.Add(b);
        }
        return highBytes.Count >= 32;
    }

    // ---------------------------------------------------------------- text

    // Byte-exact: EncodeName(DecodeName(raw)) decodes back to the same text, and raw bytes that
    // cannot be shown are written as [TK:XX] so they survive editing.
    internal static string DecodeName(byte[] raw, bool japanese)
    {
        if (raw == null || raw.Length == 0)
            return string.Empty;

        var sb = new StringBuilder(raw.Length + 16);
        int i = 0;
        while (i < raw.Length)
        {
            byte b = raw[i];

            string? token = null;
            foreach (var t in s_tokens)
                if (t.Token == b) { token = t.Text; break; }
            if (token != null)
            {
                sb.Append(token);
                i++;
                continue;
            }

            if (b < 0x20)
            {
                sb.Append($"[TK:{b:X2}]");
                i++;
                continue;
            }

            if (b < 0x80)
            {
                sb.Append((char)b);
                i++;
                continue;
            }

            // Shift-JIS double-byte character: everywhere in Japanese ROMs, otherwise only
            // the 0x81 symbol row (button glyphs such as 81 A0 = "□").
            if (i + 1 < raw.Length && (japanese || b == 0x81) && TryDecodeSjisPair(raw[i], raw[i + 1], out char ch))
            {
                sb.Append(ch);
                i += 2;
                continue;
            }

            if (japanese)
            {
                // Single-byte half-width katakana (0xA1-0xDF) or an unreadable byte.
                if (TryDecodeSjisSingle(b, out char kana))
                    sb.Append(kana);
                else
                    sb.Append($"[TK:{b:X2}]");
            }
            else
            {
                // Latin-1 accented letters (e.g. E4 = "ä", D1 = "Ñ").
                if (b >= 0xA0)
                    sb.Append((char)b);
                else
                    sb.Append($"[TK:{b:X2}]");
            }
            i++;
        }

        return sb.ToString();
    }

    internal static byte[] EncodeName(string text, bool japanese)
    {
        text ??= string.Empty;
        var bytes = new List<byte>(text.Length + 8);
        int i = 0;

        while (i < text.Length)
        {
            if (i + 7 <= text.Length && text[i] == '[' && text[i + 6] == ']' &&
                text.AsSpan(i, 4).SequenceEqual("[TK:") &&
                byte.TryParse(text.AsSpan(i + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte tk))
            {
                bytes.Add(tk);
                i += 7;
                continue;
            }

            bool matched = false;
            bool atWordStart = i == 0 || !char.IsLetterOrDigit(text[i - 1]);
            foreach (var t in s_tokensLongestFirst)
            {
                if (char.IsLetter(t.Text[0]) && !atWordStart)
                    continue;
                if (i + t.Text.Length > text.Length || string.CompareOrdinal(text, i, t.Text, 0, t.Text.Length) != 0)
                    continue;
                bytes.Add(t.Token);
                i += t.Text.Length;
                matched = true;
                break;
            }
            if (matched)
                continue;

            char c = text[i++];
            if (c >= 0x20 && c < 0x80)
            {
                bytes.Add((byte)c);
            }
            else if (!japanese && c >= 0xA0 && c <= 0xFF)
            {
                bytes.Add((byte)c);
            }
            else
            {
                try { bytes.AddRange(ShiftJis.GetBytes(new[] { c })); }
                catch (EncoderFallbackException) { bytes.Add((byte)'?'); }
            }
        }

        return bytes.ToArray();
    }

    private static bool TryDecodeSjisPair(byte lead, byte trail, out char ch)
    {
        ch = '\0';
        try
        {
            var s = ShiftJis.GetString(new[] { lead, trail });
            if (s.Length != 1)
                return false;
            var back = ShiftJis.GetBytes(s);
            if (back.Length != 2 || back[0] != lead || back[1] != trail)
                return false;
            ch = s[0];
            return true;
        }
        catch (DecoderFallbackException) { return false; }
        catch (EncoderFallbackException) { return false; }
    }

    private static bool TryDecodeSjisSingle(byte b, out char ch)
    {
        ch = '\0';
        if (b < 0xA1 || b > 0xDF)
            return false;
        try
        {
            var s = ShiftJis.GetString(new[] { b });
            if (s.Length != 1)
                return false;
            ch = s[0];
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }

    // ---------------------------------------------------------------- raw record bookkeeping

    private static int GetImmediatePaddingLength(byte[] rom, int start)
    {
        if (rom == null || start < 0 || start >= rom.Length)
            return 0;

        int i = start;
        while (i < rom.Length && rom[i] == 0xFF)
            i++;

        return i - start;
    }

    private static bool HasStoredRawGameTitle(GameEntry game) =>
        s_rawGameTitles.TryGetValue(game, out _);

    private static bool HasStoredRawCheatRecord(CheatEntry cheat) =>
        s_rawCheatRecords.TryGetValue(cheat, out _);

    private static void AddOrUpdateGameTitleRaw(GameEntry game, byte[] rawTitle) =>
        s_rawGameTitles.AddOrUpdate(game, rawTitle ?? Array.Empty<byte>());

    private static void AddOrUpdateCheatRaw(CheatEntry cheat, byte[] rawRecord) =>
        s_rawCheatRecords.AddOrUpdate(cheat, rawRecord ?? Array.Empty<byte>());

    private static bool RawGameTitleMatches(GameEntry game, bool japanese, out byte[] rawTitle)
    {
        rawTitle = Array.Empty<byte>();
        if (!s_rawGameTitles.TryGetValue(game, out var stored))
            return false;

        if (!string.Equals(game.Title ?? string.Empty, DecodeName(stored, japanese), StringComparison.Ordinal))
            return false;

        rawTitle = stored;
        return true;
    }

    private static bool RawCheatRecordMatches(CheatEntry cheat, bool japanese, out byte[] rawRecord)
    {
        rawRecord = Array.Empty<byte>();
        if (!s_rawCheatRecords.TryGetValue(cheat, out var stored))
            return false;

        int p = 0;
        if (!TryParseCheatEntry(stored, ref p, stored.Length, japanese, out var parsed) || p != stored.Length)
            return false;

        if (!string.Equals(cheat.Name ?? string.Empty, parsed.Name, StringComparison.Ordinal))
            return false;
        if (cheat.NameRaw != null && !cheat.NameRaw.AsSpan().SequenceEqual(parsed.NameRaw))
            return false;

        var lines = cheat.IsNoCodeNote ? new List<CodeLine>() : cheat.Lines;
        if (lines.Count != parsed.Lines.Count)
            return false;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Address != parsed.Lines[i].Address || lines[i].Value != parsed.Lines[i].Value)
                return false;
        }

        rawRecord = stored;
        return true;
    }
}
