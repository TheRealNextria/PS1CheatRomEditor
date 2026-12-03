using System.Runtime.CompilerServices;
using System.Text;
using XplorerCheatEditorWinForms.Models;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// GameShark (USA) v1.99 cheat database.
///
/// Layout (directly after the "--- New Game ---\0" "00" template record):
///   game : title\0, cheatCount ('0'+n), masterLines ('0'+n), [align 4, master lines]
///   cheat: name\0,  lineCount  ('0'+n), enabled ('1' / '0'),  [align 4, lines]
///   line : address u32 LE, value u16 LE, 00 00   (8 bytes; 0x90 codes: value u32 LE)
/// A cheat with several lines may also be stored as consecutive records with the same
/// name (e.g. "D": Infinite Time = 5 records of 1 line). Those are shown as one cheat,
/// like later GameShark versions do, and written back split the same way.
/// The list ends at the 0xFF padding; there is no game count header.
/// Third-party Action Replay carts (EMS, CCL, Blue Cheetah, Innovation, PSX-Vision, AR 3.3)
/// use the same layout after a "------  New Game  Record  ------" template, and pad lines
/// to 4 bytes with whatever the flash held (0x00, 0xFF or leftovers of older data), so the
/// pad bytes are kept per record. Those carts store names without word tokens; Japanese
/// ones (EMS, PSX-Vision) write titles and names in Shift-JIS.
/// Cheat names use word tokens, but with a different table than v2.0 and later.
/// </summary>
public sealed class GameShark199 : IRomFormat
{
    public string FormatId => "gameshark_1_99";

    public const string MasterCodeName = "(M) Master Code";

    // Counts are stored as '0' + n, also above 9 (e.g. '<' = 12 cheats for ALIEN TRILOGY).
    // Kept within printable ASCII ('0'..'~').
    private const int MaxCount = 0x7E - '0';

    private static readonly byte[][] s_templateRecords =
    {
        Encoding.ASCII.GetBytes("--- New Game ---\0" + "00"),
        Encoding.ASCII.GetBytes("------  New Game  Record  ------\0" + "00"),
    };

    // Reading state for one list: pad bytes seen and how names are encoded.
    private sealed class ListStyle
    {
        public int ZeroPads, FfPads;
        public bool UsesTokens = true;
        public bool ShiftJis;
        public byte DefaultPad => FfPads > ZeroPads ? (byte)0xFF : (byte)0x00;
    }

    // The pad bytes each record of a cheat was stored with, so an unchanged save is identical.
    private static readonly ConditionalWeakTable<CheatEntry, List<byte[]>> s_padBytes = new();
    private static readonly ConditionalWeakTable<GameEntry, byte[]> s_rawTitles = new();

    private static readonly Lazy<Encoding?> s_shiftJis = new(() =>
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch { return null; }
    });

    // Word tokens of v1.99 (derived by matching cheats against GameShark v2.0 by their codes,
    // e.g. 0xFF 0xFE " P1" here is "Infinite Health P1" in v2.0).
    internal static readonly (byte Token, string Text)[] s_tokens =
    {
        (0xFF, "Infinite "),
        (0xFE, "Health"),
        (0xFD, "Team"),
        (0xFC, "Have "),
        (0xFB, "Unlimited "),
        (0xFA, "Maximum "),
        (0xF9, "Missiles"),
    };

    public static int? ManualCheatBlockStart { get; set; }

    private static readonly ConditionalWeakTable<CheatEntry, object> s_masterCheats = new();
    private static readonly ConditionalWeakTable<RomDocument, byte[]> s_rawTrailingTail = new();
    private static readonly ConditionalWeakTable<RomDocument, ListStyle> s_listStyle = new();
    // Line counts per record for cheats that were stored as several same-named records.
    private static readonly ConditionalWeakTable<CheatEntry, List<int>> s_recordSplit = new();

    public bool TryProbe(byte[] rom, out string reason)
    {
        reason = "";
        if (TryFindStart(rom, out int start) && CountGames(rom, start) > 0)
        {
            reason = $"Matched GameShark v1.99-style cheat database at 0x{start:X}.";
            return true;
        }

        reason = "No GameShark v1.99-style cheat database found.";
        return false;
    }

    public RomDocument Parse(string sourcePath, byte[] rom)
    {
        if (!TryFindStart(rom, out int start))
            throw new InvalidOperationException("Could not locate the GameShark v1.99 cheat database.");

        var doc = new RomDocument
        {
            FormatId = FormatId,
            SourcePath = sourcePath,
            RomBytes = rom,
            CheatBlockOffset = start,
        };

        int p = start;
        var style = new ListStyle();
        while (p < rom.Length && !IsPadding(rom, p))
        {
            int q = p;
            if (!TryReadGame(rom, ref q, style, out var game))
                break;
            doc.Games.Add(game);
            p = q;
        }

        if (doc.Games.Count == 0)
            throw new InvalidOperationException(
                $"No GameShark v1.99 games could be read at 0x{start:X}.");

        // Anything between the last readable game and the 0xFF padding is kept as-is.
        int end = p;
        while (end < rom.Length && !IsPadding(rom, end))
            end++;

        doc.CheatBlockEndOffset = end;
        SetTail(doc, rom.AsSpan(p, end - p).ToArray());
        // Titles never hold tokens: Shift-JIS pairs there mark a Japanese list. Such lists
        // (and lists without any token byte in their names) are decoded without tokens.
        // Names without the 0xFD-0xFF tokens (never Shift-JIS bytes) but with Shift-JIS pairs
        // also mean a Shift-JIS list (e.g. full-width letters on AR 3.3).
        var names = doc.Games.SelectMany(g => g.Cheats).Where(c => c.NameRaw != null).Select(c => c.NameRaw!).ToList();
        bool namesHaveHighTokens = names.Any(n => n.Any(b => b >= 0xFD));
        style.ShiftJis = doc.Games.Sum(g => CountSjisPairs(RawTitle(g))) >= 3
            || (!namesHaveHighTokens && names.Any(n => CountSjisPairs(n) > 0));
        style.UsesTokens = !style.ShiftJis && names.Any(n => n.Any(b => s_tokens.Any(t => t.Token == b)));
        s_listStyle.AddOrUpdate(doc, style);

        foreach (var game in doc.Games)
        {
            game.Title = DecodeText(RawTitle(game), style);
            foreach (var cheat in game.Cheats.Where(c => c.NameRaw != null))
            {
                bool off = cheat.Name.EndsWith(" .off", StringComparison.Ordinal);
                cheat.Name = DecodeText(cheat.NameRaw!, style) + (off ? " .off" : "");
            }
        }
        return doc;
    }

    public byte[] Build(RomDocument doc)
    {
        byte[] rom = (byte[])doc.RomBytes.Clone();

        int start = doc.CheatBlockOffset;
        int capacityEnd = doc.CheatBlockEndOffset;
        while (capacityEnd < rom.Length && rom[capacityEnd] == 0xFF)
            capacityEnd++;
        int capacity = capacityEnd - start;
        if (start <= 0 || capacity < 0)
            throw new InvalidOperationException("Invalid GameShark v1.99 cheat block.");

        var buf = new List<byte>(capacity);
        s_listStyle.TryGetValue(doc, out var style);
        byte defaultPad = style?.DefaultPad ?? 0x00;
        style ??= new ListStyle();

        foreach (var game in doc.Games.Where(g => !string.IsNullOrWhiteSpace(g.Title)))
        {
            var master = game.Cheats.Where(IsMasterCode).ToList();
            var masterLines = master.SelectMany(c => c.Lines).ToList();
            CheckCount(masterLines.Count, $"Game '{game.Title}' has {masterLines.Count} master code lines");

            var records = new List<(byte[] Name, bool Enabled, List<CodeLine> Lines, byte[] Pad)>();
            foreach (var cheat in game.Cheats.Where(c => !IsMasterCode(c)))
            {
                string name = cheat.Name ?? string.Empty;
                bool enabled = true;
                if (name.EndsWith(" .off", StringComparison.Ordinal))
                {
                    enabled = false;
                    name = name.Substring(0, name.Length - 5);
                }

                byte[] nameBytes = cheat.NameRaw != null && DecodeText(cheat.NameRaw, style) == name
                    ? cheat.NameRaw
                    : EncodeText(name, style);

                var lines = cheat.IsNoCodeNote ? new List<CodeLine>() : cheat.Lines.ToList();
                int recordIndex = 0;
                foreach (int count in SplitLines(cheat, lines.Count))
                {
                    records.Add((nameBytes, enabled, lines.Take(count).ToList(), PadFor(cheat, recordIndex++, defaultPad)));
                    lines = lines.Skip(count).ToList();
                }
            }

            CheckCount(records.Count, $"Game '{game.Title}' needs {records.Count} cheat records");

            var rawTitle = RawTitle(game);
            buf.AddRange(rawTitle.Length > 0 && DecodeText(rawTitle, style) == game.Title ? rawTitle : EncodeText(game.Title, style));
            buf.Add(0x00);
            buf.Add((byte)('0' + records.Count));
            buf.Add((byte)('0' + masterLines.Count));
            WriteLines(buf, start, masterLines, PadFor(master.FirstOrDefault(), 0, defaultPad));

            foreach (var (nameBytes, enabled, lines, pad) in records)
            {
                buf.AddRange(nameBytes);
                buf.Add(0x00);
                buf.Add((byte)('0' + lines.Count));
                buf.Add((byte)(enabled ? '1' : '0'));
                WriteLines(buf, start, lines, pad);
            }
        }

        if (s_rawTrailingTail.TryGetValue(doc, out var tail))
            buf.AddRange(tail);

        if (buf.Count > capacity)
            throw new InvalidOperationException(
                $"GameShark v1.99 cheat database grew too large ({buf.Count} bytes) for available space ({capacity} bytes).");

        for (int i = start; i < capacityEnd; i++)
            rom[i] = 0xFF;
        for (int i = 0; i < buf.Count; i++)
            rom[start + i] = buf[i];

        return rom;
    }

    // How many lines go into each record: the original split when it still fits,
    // otherwise one record, or chunks of MaxCount lines for very long cheats.
    private static IEnumerable<int> SplitLines(CheatEntry cheat, int lineCount)
    {
        if (lineCount == 0)
            return new[] { 0 };
        if (s_recordSplit.TryGetValue(cheat, out var split) && split.Sum() == lineCount)
            return split;
        if (lineCount <= MaxCount)
            return new[] { lineCount };

        var chunks = new List<int>();
        for (int left = lineCount; left > 0; left -= MaxCount)
            chunks.Add(Math.Min(MaxCount, left));
        return chunks;
    }

    private static byte[] PadFor(CheatEntry? cheat, int record, byte defaultPad) =>
        cheat != null && s_padBytes.TryGetValue(cheat, out var pads) && record < pads.Count && pads[record].Length > 0
            ? pads[record]
            : new[] { defaultPad };

    private static byte[] RawTitle(GameEntry game) =>
        s_rawTitles.TryGetValue(game, out var raw) ? raw : Array.Empty<byte>();

    // ---------------------------------------------------------------- text

    private static string DecodeText(byte[] raw, ListStyle style)
    {
        if (!style.ShiftJis)
            return Gameshark.DecodeCheatName(raw, style.UsesTokens ? s_tokens : Array.Empty<(byte, string)>());

        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];
            if (b >= 0x20 && b <= 0x7E) { sb.Append((char)b); continue; }
            if (i + 1 < raw.Length && TryDecodeSjisPair(b, raw[i + 1], out char c)) { sb.Append(c); i++; continue; }
            if (b >= 0xA1 && b <= 0xDF) { sb.Append((char)(0xFF61 + (b - 0xA1))); continue; }
            sb.Append($"[TK:{b:X2}]");
        }
        return sb.ToString();
    }

    private static byte[] EncodeText(string text, ListStyle style)
    {
        if (!style.ShiftJis)
            return Gameshark.EncodeCheatName(text, style.UsesTokens ? s_tokens : Array.Empty<(byte, string)>());

        var bytes = new List<byte>(text.Length * 2);
        var sjis = s_shiftJis.Value;
        for (int i = 0; i < text.Length; i++)
        {
            if (i + 7 <= text.Length && string.CompareOrdinal(text, i, "[TK:", 0, 4) == 0 && text[i + 6] == ']' &&
                byte.TryParse(text.AsSpan(i + 4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte tk))
            {
                bytes.Add(tk);
                i += 6;
                continue;
            }

            char c = text[i];
            if (c >= 0x20 && c <= 0x7E) { bytes.Add((byte)c); continue; }
            try
            {
                if (sjis != null) { bytes.AddRange(sjis.GetBytes(c.ToString())); continue; }
            }
            catch (EncoderFallbackException) { }
            bytes.Add((byte)'?');
        }
        return bytes.ToArray();
    }

    private static bool IsSjisLead(byte b) => (b >= 0x81 && b <= 0x9F) || (b >= 0xE0 && b <= 0xFC);

    // Only pairs that decode to one character and encode back to the same two bytes.
    private static bool TryDecodeSjisPair(byte lead, byte trail, out char c)
    {
        c = default;
        var sjis = s_shiftJis.Value;
        if (sjis == null || !IsSjisLead(lead) || trail < 0x40 || trail == 0x7F || trail > 0xFC)
            return false;
        try
        {
            string s = sjis.GetString(new[] { lead, trail });
            if (s.Length != 1)
                return false;
            var back = sjis.GetBytes(s);
            if (back.Length != 2 || back[0] != lead || back[1] != trail)
                return false;
            c = s[0];
            return true;
        }
        catch (DecoderFallbackException) { return false; }
        catch (EncoderFallbackException) { return false; }
    }

    private static int CountSjisPairs(byte[] raw)
    {
        int n = 0;
        for (int i = 0; i + 1 < raw.Length; i++)
            if (TryDecodeSjisPair(raw[i], raw[i + 1], out _)) { n++; i++; }
        return n;
    }

    public static bool IsMasterCode(CheatEntry cheat) =>
        cheat != null && s_masterCheats.TryGetValue(cheat, out _);

    // ---------------------------------------------------------------- reading

    private static bool TryFindStart(byte[] rom, out int start)
    {
        start = 0;
        if (rom == null || rom.Length < 0x1000)
            return false;

        if (ManualCheatBlockStart is int manual)
        {
            if (manual <= 0 || manual >= rom.Length)
                return false;
            start = manual;
            return true;
        }

        foreach (var template in s_templateRecords)
        {
            int idx = rom.AsSpan().IndexOf(template);
            if (idx < 0)
                continue;

            start = idx + template.Length;
            return true;
        }

        // Same template with other text in the middle (EMS 1.4c writes it in Shift-JIS).
        var open = Encoding.ASCII.GetBytes("------  ");
        var close = Encoding.ASCII.GetBytes("  ------\0" + "00");
        for (int from = 0; from < rom.Length;)
        {
            int idx = rom.AsSpan(from).IndexOf(open);
            if (idx < 0)
                break;
            idx += from;
            int window = Math.Min(rom.Length - (idx + open.Length), 48);
            int rel = window > 0 ? rom.AsSpan(idx + open.Length, window).IndexOf(close) : -1;
            if (rel > 0 && !rom.AsSpan(idx + open.Length, rel).Contains((byte)0x00))
            {
                start = idx + open.Length + rel + close.Length;
                return true;
            }
            from = idx + 1;
        }

        return false;
    }

    // The list ends where the 0xFF fill starts. A single 0xFF is not enough:
    // 0xFF is also the "Infinite " word token inside cheat names.
    private static bool IsPadding(byte[] rom, int p)
    {
        int end = Math.Min(rom.Length, p + 16);
        for (int i = p; i < end; i++)
            if (rom[i] != 0xFF)
                return false;
        return true;
    }

    private static int CountGames(byte[] rom, int start)
    {
        int p = start, count = 0;
        var style = new ListStyle();
        while (p < rom.Length && !IsPadding(rom, p) && TryReadGame(rom, ref p, style, out _))
            count++;
        return count;
    }

    private static bool TryReadGame(byte[] rom, ref int p, ListStyle style, out GameEntry game)
    {
        game = new GameEntry();

        if (!TryReadZ(rom, ref p, 96, out var titleBytes) || titleBytes.Length == 0)
            return false;
        if (titleBytes.Any(b => b < 0x20 || b == 0x7F))
            return false;
        if (!TryReadCount(rom, p, out int cheatCount) || !TryReadCount(rom, p + 1, out int masterCount))
            return false;
        p += 2;

        game.Title = Encoding.ASCII.GetString(titleBytes);
        s_rawTitles.AddOrUpdate(game, titleBytes);

        if (masterCount > 0)
        {
            var master = new CheatEntry { Name = MasterCodeName };
            if (!TryReadLines(rom, ref p, masterCount, style, master.Lines, out var masterPad))
                return false;
            s_padBytes.AddOrUpdate(master, new List<byte[]> { masterPad });
            s_masterCheats.AddOrUpdate(master, new object());
            game.Cheats.Add(master);
        }

        CheatEntry? prev = null;
        byte[]? prevName = null;
        byte prevFlag = 0;

        for (int i = 0; i < cheatCount; i++)
        {
            if (!TryReadZ(rom, ref p, 96, out var nameBytes))
                return false;
            if (!TryReadCount(rom, p, out int lineCount))
                return false;
            byte flag = p + 1 < rom.Length ? rom[p + 1] : (byte)0;
            if (flag != (byte)'0' && flag != (byte)'1')
                return false;
            p += 2;

            var lines = new List<CodeLine>();
            if (!TryReadLines(rom, ref p, lineCount, style, lines, out var pad))
                return false;

            // Same name and on/off state as the previous record: continuation of that cheat.
            if (prev != null && lineCount > 0 && prev.Lines.Count > 0 &&
                flag == prevFlag && prevName!.AsSpan().SequenceEqual(nameBytes))
            {
                if (!s_recordSplit.TryGetValue(prev, out var split))
                {
                    split = new List<int> { prev.Lines.Count };
                    s_recordSplit.AddOrUpdate(prev, split);
                }
                split.Add(lineCount);
                prev.Lines.AddRange(lines);
                if (s_padBytes.TryGetValue(prev, out var prevPads))
                    prevPads.Add(pad);
                continue;
            }

            var cheat = new CheatEntry
            {
                NameRaw = nameBytes,
                Name = Gameshark.DecodeCheatName(nameBytes, s_tokens) + (flag == (byte)'0' ? " .off" : ""),
                IsNoCodeNote = lineCount == 0,
            };
            cheat.Lines.AddRange(lines);
            s_padBytes.AddOrUpdate(cheat, new List<byte[]> { pad });
            game.Cheats.Add(cheat);

            prev = cheat;
            prevName = nameBytes;
            prevFlag = flag;
        }

        return true;
    }

    private static bool TryReadCount(byte[] rom, int p, out int count)
    {
        count = 0;
        if (p >= rom.Length || rom[p] < (byte)'0' || rom[p] > (byte)'0' + MaxCount)
            return false;
        count = rom[p] - '0';
        return true;
    }

    private static bool TryReadLines(byte[] rom, ref int p, int count, ListStyle style, List<CodeLine> lines, out byte[] pad)
    {
        pad = Array.Empty<byte>();
        if (count == 0)
            return true;

        // Pad bytes up to 4-byte alignment: 0x00 on GameShark, on third-party carts whatever
        // the flash held there (0xFF or leftovers). The lines after them must be valid.
        int padStart = p;
        while (p % 4 != 0)
        {
            if (p >= rom.Length)
                return false;
            byte b = rom[p];
            if (b == 0x00) style.ZeroPads++;
            else if (b == 0xFF) style.FfPads++;
            p++;
        }
        pad = rom.AsSpan(padStart, p - padStart).ToArray();

        if (p + count * 8 > rom.Length)
            return false;

        for (int i = 0; i < count; i++)
        {
            uint addr = (uint)(rom[p] | rom[p + 1] << 8 | rom[p + 2] << 16 | rom[p + 3] << 24);
            ushort val = (ushort)(rom[p + 4] | rom[p + 5] << 8);
            ushort high = (ushort)(rom[p + 6] | rom[p + 7] << 8);
            // Only 0x90 codes (32-bit write, later Action Replay carts) use the upper value bytes.
            if (high != 0 && (addr >> 24) != 0x90)
                return false;
            lines.Add(new CodeLine { Address = addr, Value = val, ValueHigh = high });
            p += 8;
        }

        return true;
    }

    private static bool TryReadZ(byte[] rom, ref int p, int maxLen, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        int end = Math.Min(rom.Length, p + maxLen + 1);
        for (int i = p; i < end; i++)
        {
            if (rom[i] == 0x00)
            {
                bytes = rom.AsSpan(p, i - p).ToArray();
                p = i + 1;
                return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- writing

    private static void CheckCount(int count, string what)
    {
        if (count > MaxCount)
            throw new InvalidOperationException(
                $"{what}; GameShark v1.99 supports at most {MaxCount}.");
    }

    private static void WriteAsciiZ(List<byte> buf, string text)
    {
        foreach (char c in text)
            buf.Add(c >= 0x20 && c <= 0x7E ? (byte)c : (byte)'?');
        buf.Add(0x00);
    }

    // Lines are aligned to 4 bytes in ROM; 'start' is the ROM offset of buf[0].
    // 'pad' holds the record's original pad bytes: reused as-is when the same number is
    // needed, otherwise its first byte fills the gap.
    private static void WriteLines(List<byte> buf, int start, IList<CodeLine> lines, byte[] pad)
    {
        if (lines.Count == 0)
            return;

        int needed = (4 - (start + buf.Count) % 4) % 4;
        for (int i = 0; i < needed; i++)
            buf.Add(pad.Length == needed ? pad[i] : pad.Length > 0 ? pad[0] : (byte)0x00);

        foreach (var line in lines)
        {
            buf.Add((byte)(line.Address & 0xFF));
            buf.Add((byte)((line.Address >> 8) & 0xFF));
            buf.Add((byte)((line.Address >> 16) & 0xFF));
            buf.Add((byte)((line.Address >> 24) & 0xFF));
            buf.Add((byte)(line.Value & 0xFF));
            buf.Add((byte)((line.Value >> 8) & 0xFF));
            buf.Add((byte)(line.ValueHigh & 0xFF));
            buf.Add((byte)((line.ValueHigh >> 8) & 0xFF));
        }
    }

    private static void SetTail(RomDocument doc, byte[] tail)
    {
        s_rawTrailingTail.AddOrUpdate(doc, tail);
    }
}
