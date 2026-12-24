using System.Linq;

using System.Text;
using System.Runtime.CompilerServices;
using XplorerCheatEditorWinForms.Models;

namespace XplorerCheatEditorWinForms.Services;

public sealed class Gameshark : IRomFormat
{
    public string FormatId => "gameshark_3_2";

    public static int? ManualCheatBlockStart { get; set; }

    // When set, the database is also found by its header game count at the usual offsets
    // (cartridges whose list does not start with ACE COMBAT 2, e.g. Japanese Pro Action Replay).
    // The registry tries this instance after Equalizer, so ROMs that already matched keep their parser.
    private readonly bool _headerScan;

    public Gameshark() : this(headerScan: false) { }

    public Gameshark(bool headerScan) => _headerScan = headerScan;

    private static readonly ConditionalWeakTable<CheatEntry, byte[]> s_rawCheatRecords = new();
    private static readonly ConditionalWeakTable<GameEntry, byte[]> s_rawGameTitles = new();
    private static readonly ConditionalWeakTable<RomDocument, byte[]> s_rawTrailingTail = new();

    public bool TryProbe(byte[] rom, out string reason)
    {
        reason = "";

        if (rom == null || rom.Length < 0x1000)
        {
            reason = "ROM is too small.";
            return false;
        }

        if (TryFindDatabaseStart(rom, _headerScan, out int start))
        {
            reason = $"Matched GameShark 3.2-style cheat database at 0x{start:X}.";
            return true;
        }

        reason = "No GameShark 3.2-style cheat database found.";
        return false;
    }

    public RomDocument Parse(string sourcePath, byte[] rom)
    {
        if (!TryFindDatabaseStart(rom, _headerScan, out int start))
            throw new InvalidOperationException("Could not locate GameShark cheat database.");

        var doc = new RomDocument
        {
            FormatId = FormatId,
            SourcePath = sourcePath,
            RomBytes = rom,
            CheatBlockOffset = start,
        };

        // The two bytes before the database hold the number of games (big-endian).
        // Stop there: re-flashed carts can contain stale records after the real list.
        int headerCount = start >= 2 ? (rom[start - 2] << 8) | rom[start - 1] : 0;
        bool useHeaderCount = headerCount > 0 && headerCount < 0x2000;

        doc.Games.AddRange(ReadGames(rom, start, rom.Length, useHeaderCount ? headerCount : int.MaxValue, null, out int lastGood));

        if (doc.Games.Count == 0)
            throw new InvalidOperationException(
                $"No GameShark games could be read at 0x{start:X}. This ROM version is not supported yet (saving it would damage the cheat list).");

        doc.CheatBlockEndOffset = FindCheatBlockEnd(rom, start);
        if (doc.CheatBlockEndOffset > lastGood)
            AddOrUpdateTrailingTailRaw(doc, rom.Skip(lastGood).Take(doc.CheatBlockEndOffset - lastGood).ToArray());
        else
            AddOrUpdateTrailingTailRaw(doc, Array.Empty<byte>());
        return doc;
    }

    public byte[] Build(RomDocument doc)
    {
        byte[] rom = (byte[])doc.RomBytes.Clone();

        int start = doc.CheatBlockOffset;
        int paddingLength = GetImmediatePaddingLength(rom, doc.CheatBlockEndOffset);
        int capacityEnd = doc.CheatBlockEndOffset + paddingLength;
        int capacity = capacityEnd - start;
        if (capacity < 0)
            throw new InvalidOperationException("Invalid GameShark cheat block capacity.");

        var buf = BuildGameList(doc, out int totalGames);

        if (TryGetTrailingTailRaw(doc, out var trailingTail) && trailingTail.Length > 0)
            buf.AddRange(trailingTail);

        if (buf.Count > capacity)
            throw new InvalidOperationException($"GameShark cheat database grew too large ({buf.Count} bytes) for available space ({capacity} bytes).");

        if (start < 2)
            throw new InvalidOperationException("Cheat block offset is too small to contain GameShark bank/count bytes.");

		ushort gameCount = (ushort)totalGames;

		rom[start - 2] = (byte)(gameCount >> 8);   // high byte
		rom[start - 1] = (byte)(gameCount & 0xFF); // low byte

        for (int i = start; i < capacityEnd; i++)
            rom[i] = 0xFF;

        for (int i = 0; i < buf.Count; i++)
            rom[start + i] = buf[i];

        return rom;
    }


    // Reads game records from start up to limit. Stops after maxGames games, when stopAt(p)
    // returns true at the start of a record, or at the first record that does not parse.
    internal static List<GameEntry> ReadGames(byte[] rom, int start, int limit, int maxGames, Func<int, bool>? stopAt, out int lastGood)
    {
        var games = new List<GameEntry>();
        int p = start;
        lastGood = start;
        int safety = 0;

        while (p < limit && safety++ < 200000)
        {
            if (games.Count >= maxGames)
                break;
            if (stopAt != null && stopAt(p))
                break;

            while (p < limit && (rom[p] == 0x00 || rom[p] == 0xFF)) p++;
            if (p >= limit) break;

            int gameStart = p;
            if (!TryReadTitleZ(rom, ref p, 96, out string titleRaw))
                break;

            // Keep the title exactly as stored (some have trailing spaces, e.g. "ALUNDRA ").
            string title = titleRaw;
            if (!IsLikelyGameTitle(title.Trim()))
                break;

            if (p >= rom.Length)
                break;

            int cheatCount = rom[p++];
			if (cheatCount > 255)
                break;

            var game = new GameEntry { Title = title };
            AddOrUpdateGameTitleRaw(game, rom.Skip(gameStart).Take((p - gameStart) - 1).ToArray());
            bool ok = true;

            for (int i = 0; i < cheatCount; i++)
            {
                int cheatStart = p;
                if (!TryParseCheat(rom, ref p, out var cheat))
                {
                    ok = false;
                    break;
                }
                AddOrUpdateCheatRaw(cheat, rom.Skip(cheatStart).Take(p - cheatStart).ToArray());
                game.Cheats.Add(cheat);
            }

            if (!ok)
                break;

            games.Add(game);
            lastGood = p;

            if (p <= gameStart)
                break;
        }

        return games;
    }

    // Serialises the games: originals keep their order, new games are inserted alphabetically.
    internal static List<byte> BuildGameList(RomDocument doc, out int gameCount)
    {
        var buf = new List<byte>();

        void WriteNameZ(string text)
        {
            var enc = EncodeCheatName(text ?? string.Empty);
            buf.AddRange(enc);
            buf.Add(0x00);
        }

        void WriteCheatNameZ(CheatEntry cheat, string text)
        {
            text ??= string.Empty;

            if (cheat.NameRaw != null)
            {
                string decodedRaw = DecodeCheatName(cheat.NameRaw);
                if (string.Equals(text, decodedRaw, StringComparison.Ordinal))
                {
                    buf.AddRange(cheat.NameRaw);
                    buf.Add(0x00);
                    return;
                }
            }

            WriteNameZ(text);
        }

		var existingGames = doc.Games
		    .Where(g => !string.IsNullOrWhiteSpace(g.Title) && HasOriginalGameRecord(g))
		    .ToList();

		var newGames = doc.Games
		    .Where(g => !string.IsNullOrWhiteSpace(g.Title) && !HasOriginalGameRecord(g))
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

        foreach (var game in orderedGames)
        {
            if (RawGameTitleMatches(game, out var rawTitle))
                buf.AddRange(rawTitle);
            else
                buf.AddRange(EncodeTitle(game.Title));
            buf.Add(0x00);

			var cheats = game.Cheats
			    .OrderBy(c => HasOriginalCheatRecord(c) ? 1 : 0)
			    .ToList();

            if (cheats.Count > 255)
                throw new InvalidOperationException($"Game '{game.Title}' has too many cheats ({cheats.Count}).");

            buf.Add((byte)cheats.Count);

            foreach (var cheat in cheats)
            {
                if (RawCheatRecordMatches(cheat, out var rawRecord))
                {
                    buf.AddRange(rawRecord);
                    continue;
                }

                string cheatName = cheat.Name ?? string.Empty;
                bool enabled = true;

                if (cheatName.EndsWith(" .off", StringComparison.Ordinal))
                {
                    enabled = false;
                    cheatName = cheatName.Substring(0, cheatName.Length - 5);
                }

                if (cheat.IsNoCodeNote || cheat.Lines.Count == 0)
                {
                    // Text-only note: name, terminator, then a count byte with zero lines.
                    WriteCheatNameZ(cheat, cheatName);
                    buf.Add((byte)(enabled ? 0x80 : 0x00));
                    continue;
                }

                WriteCheatNameZ(cheat, cheatName);

                int lineCount = cheat.Lines.Count;
                if (lineCount <= 0 || lineCount > 0x7F)
                    throw new InvalidOperationException($"Cheat '{cheat.Name}' has invalid line count {lineCount}.");

                byte flagsCount = (byte)(enabled ? (0x80 | lineCount) : lineCount);
                buf.Add(flagsCount);

                foreach (var line in cheat.Lines)
                {
                    buf.Add((byte)((line.Address >> 24) & 0xFF));
                    buf.Add((byte)((line.Address >> 16) & 0xFF));
                    buf.Add((byte)((line.Address >> 8) & 0xFF));
                    buf.Add((byte)(line.Address & 0xFF));
                    buf.Add((byte)((line.Value >> 8) & 0xFF));
                    buf.Add((byte)(line.Value & 0xFF));
                }
            }
        }

        gameCount = orderedGames.Count;
        return buf;
    }

    private static void AddOrUpdateCheatRaw(CheatEntry key, byte[] value)
    {
        s_rawCheatRecords.Remove(key);
        s_rawCheatRecords.Add(key, value);
    }

    private static void AddOrUpdateGameTitleRaw(GameEntry key, byte[] value)
    {
        s_rawGameTitles.Remove(key);
        s_rawGameTitles.Add(key, value);
    }


    private static void AddOrUpdateTrailingTailRaw(RomDocument doc, byte[] value)
    {
        s_rawTrailingTail.Remove(doc);
        s_rawTrailingTail.Add(doc, value);
    }

    private static bool TryGetTrailingTailRaw(RomDocument doc, out byte[] tail)
    {
        tail = Array.Empty<byte>();
        if (!s_rawTrailingTail.TryGetValue(doc, out var foundTail) || foundTail == null)
            return false;

        tail = foundTail;
        return true;
    }

    private static bool HasOriginalGameRecord(GameEntry game)
    {
        return game != null && s_rawGameTitles.TryGetValue(game, out var raw) && raw != null && raw.Length > 0;
    }

    private static bool HasOriginalCheatRecord(CheatEntry cheat)
    {
        return cheat != null && s_rawCheatRecords.TryGetValue(cheat, out var raw) && raw != null && raw.Length > 0;
    }

    private static bool RawGameTitleMatches(GameEntry game, out byte[] rawTitle)
    {
        rawTitle = Array.Empty<byte>();
        if (!s_rawGameTitles.TryGetValue(game, out var foundRawTitle) || foundRawTitle == null)
            return false;

        rawTitle = foundRawTitle;

        string decoded = DecodeTitle(rawTitle);
        return string.Equals(game.Title ?? string.Empty, decoded, StringComparison.Ordinal);
    }

    private static bool RawCheatRecordMatches(CheatEntry cheat, out byte[] rawRecord)
    {
        rawRecord = Array.Empty<byte>();
        if (!s_rawCheatRecords.TryGetValue(cheat, out var foundRawRecord) || foundRawRecord == null || foundRawRecord.Length == 0)
            return false;

        rawRecord = foundRawRecord;

        string currentName = cheat.Name ?? string.Empty;
        bool currentEnabled = true;
        if (currentName.EndsWith(" .off", StringComparison.Ordinal))
        {
            currentEnabled = false;
            currentName = currentName.Substring(0, currentName.Length - 5);
        }

        int p = 0;
        if (!TryReadCheatNameBytes(rawRecord, ref p, out var rawName))
            return false;
        if (p >= rawRecord.Length)
            return false;

        if ((rawRecord[p] & 0x7F) == 0)
        {
            return (cheat.IsNoCodeNote || cheat.Lines.Count == 0)
                && p + 1 == rawRecord.Length
                && currentEnabled == ((rawRecord[p] & 0x80) != 0)
                && string.Equals(currentName, DecodeCheatName(rawName), StringComparison.Ordinal);
        }

        int flagsCount = rawRecord[p++];
        int lineCount = flagsCount & 0x7F;
        bool enabled = (flagsCount & 0x80) != 0;

        if (lineCount <= 0 || p + (lineCount * 6) != rawRecord.Length)
            return false;

        string decodedName = DecodeCheatName(rawName);
        if (!string.Equals(currentName, decodedName, StringComparison.Ordinal))
            return false;
        if (currentEnabled != enabled)
            return false;
        if (cheat.IsNoCodeNote || cheat.Lines.Count != lineCount)
            return false;

        for (int i = 0; i < lineCount; i++)
        {
            uint addr = ByteHelpers.ReadU32BE(rawRecord, p);
            ushort val = ByteHelpers.ReadU16BE(rawRecord, p + 4);
            if (cheat.Lines[i].Address != addr || cheat.Lines[i].Value != val)
                return false;
            p += 6;
        }

        return true;
    }

    private static bool TryFindDatabaseStart(byte[] rom, bool headerScan, out int start)
    {
        start = 0;
        if (rom == null || rom.Length < 0x1000)
            return false;

       if (ManualCheatBlockStart.HasValue)
{
    int manual = ManualCheatBlockStart.Value;
    if (manual >= 0 && manual < rom.Length)
            {
                start = manual;

                // A JSON entry matched by version string can carry the offset of a sibling
                // cartridge (e.g. Japanese PAR2 v2.3 vs GameShark USA v2.3). If no list starts
                // there but one with a matching header count does at another usual offset, use that.
                if (!HeaderCountMatchesList(rom, manual))
                {
                    foreach (int candidate in s_headerScanOffsets)
                    {
                        if (candidate != manual && HeaderCountMatchesList(rom, candidate))
                        {
                            start = candidate;
                            break;
                        }
                    }
                }
                return true;
            }
        }

        // GameShark 3.2 dump we are targeting starts here.
        const int knownStart = 0x5F004;
        if (LooksLikeDatabaseAt(rom, knownStart))
        {
            start = knownStart;
            return true;
        }

        // Conservative fallback: look for the known first-title sequence anywhere in the ROM.
        // This avoids false positives on Xplorer ROMs.
        byte[] aceCombat2 = Encoding.ASCII.GetBytes("ACE COMBAT 2");
        for (int i = 0; i <= rom.Length - aceCombat2.Length - 1; i++)
        {
            bool match = true;
            for (int j = 0; j < aceCombat2.Length; j++)
            {
                if (rom[i + j] != aceCombat2[j]) { match = false; break; }
            }
            if (!match) continue;

            if (LooksLikeDatabaseAt(rom, i))
            {
                start = i;
                return true;
            }
        }

        if (headerScan)
        {
            foreach (int candidate in s_headerScanOffsets)
            {
                if (HeaderCountMatchesList(rom, candidate))
                {
                    start = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    // Offsets where GameShark-family cartridges keep the list (count in the two bytes before it).
    private static readonly int[] s_headerScanOffsets = { 0x2C004, 0x24004, 0x1F004, 0x5F004 };

    // True when exactly the header's number of games can be read from start.
    // This is strict enough to reject other formats at the same offset.
    private static bool HeaderCountMatchesList(byte[] rom, int start)
    {
        if (start < 2 || start >= rom.Length - 64)
            return false;

        int count = (rom[start - 2] << 8) | rom[start - 1];
        if (count < 4 || count >= 0x2000)
            return false;

        int p = start;
        for (int g = 0; g < count; g++)
        {
            if (!TryReadTitleZ(rom, ref p, 96, out string title) || !IsLikelyGameTitle(title.Trim()))
                return false;
            if (p >= rom.Length)
                return false;

            int cheatCount = rom[p++];
            if (cheatCount == 0)
                return false;
            for (int c = 0; c < cheatCount; c++)
                if (!TrySkipCheat(rom, ref p))
                    return false;
        }

        // Walking exactly 'count' well-formed games is strict enough; what follows can be
        // leftover bytes (the 2M Datel hack has 5 before its 0xFF fill).
        return p <= rom.Length;
    }

    private static bool LooksLikeDatabaseAt(byte[] rom, int start)
    {
        if (rom == null || start < 0 || start >= rom.Length - 64)
            return false;

        int p = start;

        if (!TryReadAsciiZ(rom, ref p, 96, out string title1))
            return false;
        if (!string.Equals(title1.Trim(), "ACE COMBAT 2", StringComparison.Ordinal))
            return false;

        if (p >= rom.Length) return false;
        int cheatCount1 = rom[p++];
        if (cheatCount1 != 3)
            return false;

        if (!TryReadCheatNameBytes(rom, ref p, out var cheat1NameRaw))
            return false;
        if (DecodeCheatName(cheat1NameRaw) != "Extra Planes")
            return false;
        if (p >= rom.Length) return false;
        int flagsCount1 = rom[p++];
        int lineCount1 = flagsCount1 & 0x7F;
        if (lineCount1 != 8)
            return false;
        if (p + lineCount1 * 6 > rom.Length)
            return false;
        p += lineCount1 * 6;

        if (!TrySkipCheat(rom, ref p)) return false; // Infinite Fuel
        if (!TrySkipCheat(rom, ref p)) return false; // Infinite Missiles

        if (!TryReadAsciiZ(rom, ref p, 96, out string title2))
            return false;
        if (!string.Equals(title2.Trim(), "ADIDAS POWER SOCCER", StringComparison.Ordinal))
            return false;

        if (p >= rom.Length) return false;
        int cheatCount2 = rom[p++];
        if (cheatCount2 != 2)
            return false;

        return TrueAfterTwoCheats(rom, p);
    }

    private static bool TrueAfterTwoCheats(byte[] rom, int p)
    {
        if (!TrySkipCheat(rom, ref p)) return false;
        if (!TrySkipCheat(rom, ref p)) return false;
        return true;
    }

    private static bool TrySkipCheat(byte[] rom, ref int p)
    {
        if (!TryReadCheatNameBytes(rom, ref p, out _))
            return false;
        if (p >= rom.Length) return false;

        // Text-only note records have a count byte with zero lines.
        if ((rom[p] & 0x7F) == 0)
        {
            p++;
            return true;
        }

        int flagsCount = rom[p++];
        int lineCount = flagsCount & 0x7F;
        if (lineCount <= 0 || lineCount > 255)
            return false;

        int bytesNeeded = lineCount * 6;
        if (p + bytesNeeded > rom.Length)
            return false;
        p += bytesNeeded;
        return true;
    }

    private static bool TryParseCheat(byte[] rom, ref int p, out CheatEntry cheat)
    {
        cheat = new CheatEntry();

        if (!TryReadCheatNameBytes(rom, ref p, out var nameBytes))
            return false;
        if (p >= rom.Length)
            return false;

        // Text-only note record: name, terminator, count byte with zero lines.
        if ((rom[p] & 0x7F) == 0)
        {
            bool noteEnabled = (rom[p] & 0x80) != 0;
            p++;
            cheat.NameRaw = nameBytes.ToArray();
            cheat.Name = DecodeCheatName(nameBytes);
            if (!noteEnabled)
                cheat.Name += " .off";
            cheat.IsNoCodeNote = true;
            return true;
        }

        int flagsCount = rom[p++];
        int lineCount = flagsCount & 0x7F;
        bool enabled = (flagsCount & 0x80) != 0;

        if (lineCount <= 0 || lineCount > 255)
            return false;
        if (p + lineCount * 6 > rom.Length)
            return false;

        cheat.NameRaw = nameBytes.ToArray();
        cheat.Name = DecodeCheatName(nameBytes);
        if (!enabled)
            cheat.Name += " .off";

        for (int i = 0; i < lineCount; i++)
        {
            uint addr = ByteHelpers.ReadU32BE(rom, p);
            ushort val = ByteHelpers.ReadU16BE(rom, p + 4);
            cheat.Lines.Add(new CodeLine { Address = addr, Value = val });
            p += 6;
        }

        return true;
    }


    private static bool LooksLikeCodeRecord(byte[] rom, int p)
    {
        if (p < 0 || p >= rom.Length)
            return false;

        int flagsCount = rom[p];
        int lineCount = flagsCount & 0x7F;
        if (lineCount <= 0 || lineCount > 255)
            return false;

        int bytesNeeded = 1 + (lineCount * 6);
        return p + bytesNeeded <= rom.Length;
    }

    private static bool TryReadCheatNameBytes(byte[] rom, ref int p, out byte[] nameBytes)
    {
        nameBytes = Array.Empty<byte>();
        var bytes = new List<byte>(32);
        int max = Math.Min(rom.Length, p + 96);

        while (p < max)
        {
            byte b = rom[p++];
            if (b == 0x00)
            {
                if (bytes.Count == 0) return false;
                nameBytes = bytes.ToArray();
                return true;
            }

            if (!IsAllowedCheatNameByte(b))
                return false;

            bytes.Add(b);
        }

        return false;
    }

    // Game titles: ASCII, plus half-width katakana (0xA1-0xDF) on Japanese cartridges.
    private static bool TryReadTitleZ(byte[] rom, ref int p, int maxLen, out string value)
    {
        value = string.Empty;
        int start = p;
        int end = Math.Min(rom.Length, p + maxLen);

        while (p < end)
        {
            byte b = rom[p++];
            if (b == 0x00)
            {
                if (p - 1 == start)
                    return false;
                value = DecodeTitle(rom.AsSpan(start, p - 1 - start));
                return true;
            }

            if (!(b >= 0x20 && b <= 0x7E) && !IsHalfWidthKatakana(b))
                break;
        }

        p = start;
        return false;
    }

    private static bool IsHalfWidthKatakana(byte b) => b >= 0xA1 && b <= 0xDF;

    // Shift-JIS single bytes 0xA1-0xDF map linearly onto U+FF61-U+FF9F.
    private static char KatakanaChar(byte b) => (char)(0xFF61 + (b - 0xA1));

    private static bool TryKatakanaByte(char c, out byte b)
    {
        b = 0;
        if (c < '\uFF61' || c > '\uFF9F')
            return false;
        b = (byte)(0xA1 + (c - 0xFF61));
        return true;
    }

    internal static string DecodeTitle(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (byte b in raw)
        {
            if (IsHalfWidthKatakana(b)) sb.Append(KatakanaChar(b));
            else if (b >= 0x20 && b <= 0x7E) sb.Append((char)b);
            else sb.Append($"[TK:{b:X2}]");
        }
        return sb.ToString();
    }

    private static readonly Lazy<Encoding?> s_shiftJis = new(() =>
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch { return null; }
    });

    // Only pairs that decode to one character and encode back to the same two bytes.
    private static bool TryDecodeSjisSymbol(byte trail, out char c)
    {
        c = default;
        var sjis = s_shiftJis.Value;
        if (sjis == null || trail < 0x40 || trail == 0x7F || trail > 0xFC)
            return false;
        try
        {
            string s = sjis.GetString(new byte[] { 0x81, trail });
            if (s.Length != 1)
                return false;
            var back = sjis.GetBytes(s);
            if (back.Length != 2 || back[0] != 0x81 || back[1] != trail)
                return false;
            c = s[0];
            return true;
        }
        catch { return false; }
    }

    private static bool TryEncodeSjisSymbol(char c, out byte trail)
    {
        trail = 0;
        var sjis = s_shiftJis.Value;
        if (sjis == null || c < 0x80)
            return false;
        try
        {
            var bytes = sjis.GetBytes(c.ToString());
            if (bytes.Length != 2 || bytes[0] != 0x81)
                return false;
            trail = bytes[1];
            return true;
        }
        catch { return false; }
    }

    internal static byte[] EncodeTitle(string text) => EncodeCheatName(text, Array.Empty<(byte, string)>());

    private static bool TryReadAsciiZ(byte[] rom, ref int p, int maxLen, out string value)
    {
        value = string.Empty;
        int start = p;
        int end = Math.Min(rom.Length, p + maxLen);
        var sb = new StringBuilder();

        while (p < end)
        {
            byte b = rom[p++];
            if (b == 0x00)
            {
                value = sb.ToString();
                return sb.Length > 0;
            }

            if (b < 0x20 || b > 0x7E)
                return false;

            sb.Append((char)b);
        }

        p = start;
        return false;
    }

    private static int GetImmediatePaddingLength(byte[] rom, int start)
    {
        if (rom == null || start < 0 || start >= rom.Length)
            return 0;

        int i = start;
        while (i < rom.Length && rom[i] == 0xFF)
            i++;

        return i - start;
    }

    private static int FindCheatBlockEnd(byte[] rom, int start)
    {
        for (int i = start; i < rom.Length; i++)
            if (ByteHelpers.LooksLikePaddingFF(rom, i, minRun: 128))
                return i;

        return rom.Length;
    }


    private static bool IsAllowedCheatNameByte(byte b)
    {
		return b != 0x00;
    
    }

    private static bool IsLikelyGameTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 96)
            return false;

        int letters = 0;
        foreach (char ch in title)
        {
            if (char.IsLetterOrDigit(ch)) letters++;
            if (char.IsControl(ch)) return false;
        }

        return letters >= 1;
    }

    // Word tokens as stored in the GameShark firmware's own table (e.g. v2.1 @ 0x24360).
    // The trailing spaces are part of the token text: 0xFF 0xFA " P1" = "Infinite Health P1".
    internal static readonly (byte Token, string Text)[] s_tokens =
    {
        (0xFF, "Infinite "),
        (0xFE, "Always "),
        (0xFD, "Player "),
        (0xFC, "Unlimited "),
        (0xFB, "Activate "),
        (0xFA, "Health"),
        (0xF9, "Energy"),
        (0xF8, "Lives"),
        (0xF7, "Have "),
        (0xF6, "Key"),
        (0x9C, "△"), // triangle
        (0x9E, "□"), // square
    };

    internal static byte[] EncodeCheatName(string text) => EncodeCheatName(text, s_tokens);

    internal static string DecodeCheatName(byte[] raw) => DecodeCheatName(raw, s_tokens);

    internal static byte[] EncodeCheatName(string text, (byte Token, string Text)[] tokens)
    {
        var tokensLongestFirst = tokens.OrderByDescending(t => t.Text.Length).ToArray();
        text ??= string.Empty;
        var bytes = new List<byte>(text.Length + 8);
        int i = 0;

        while (i < text.Length)
        {
            // Unknown bytes are shown as [TK:XX]; write them back unchanged.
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
            foreach (var t in tokensLongestFirst)
            {
                bool isWord = char.IsLetter(t.Text[0]);
                if (isWord && !atWordStart)
                    continue;
                if (string.CompareOrdinal(text, i, t.Text, 0, t.Text.Length) != 0 || i + t.Text.Length > text.Length)
                    continue;

                bytes.Add(t.Token);
                i += t.Text.Length;
                matched = true;
                break;
            }
            if (matched)
                continue;

            char c = text[i++];
            if (c >= 0x20 && c <= 0x7E)
                bytes.Add((byte)c);
            else if (TryKatakanaByte(c, out byte kana))
                bytes.Add(kana);
            else if (TryEncodeSjisSymbol(c, out byte trail))
            {
                bytes.Add(0x81);
                bytes.Add(trail);
            }
            else
                bytes.Add((byte)'?');
        }

        return bytes.ToArray();
    }

    internal static string DecodeCheatName(byte[] raw, (byte Token, string Text)[] tokens)
    {
        if (raw == null || raw.Length == 0)
            return string.Empty;

        var sb = new StringBuilder(raw.Length + 16);
        for (int i = 0; i < raw.Length; i++)
        {
            byte b = raw[i];

            // Shift-JIS symbols with lead byte 0x81 (e.g. 81 69 = "（") on Japanese cartridges.
            if (b == 0x81 && i + 1 < raw.Length && TryDecodeSjisSymbol(raw[i + 1], out char sym))
            {
                sb.Append(sym);
                i++;
                continue;
            }

            string? token = null;
            foreach (var t in tokens)
                if (t.Token == b) { token = t.Text; break; }

            if (token != null)
                sb.Append(token);
            else if (b >= 0x20 && b <= 0x7E)
                sb.Append((char)b);
            else if (IsHalfWidthKatakana(b))
                sb.Append(KatakanaChar(b));
            else
                sb.Append($"[TK:{b:X2}]");
        }

        return sb.ToString();
    }

}
