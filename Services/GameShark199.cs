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
///   line : address u32 LE, value u16 LE, 00 00   (8 bytes)
/// A cheat with several lines may also be stored as consecutive records with the same
/// name (e.g. "D": Infinite Time = 5 records of 1 line). Those are shown as one cheat,
/// like later GameShark versions do, and written back split the same way.
/// The list ends at the 0xFF padding; there is no game count header.
/// Cheat names use word tokens, but with a different table than v2.0 and later.
/// </summary>
public sealed class GameShark199 : IRomFormat
{
    public string FormatId => "gameshark_1_99";

    public const string MasterCodeName = "(M) Master Code";

    // Counts are stored as '0' + n, also above 9 (e.g. '<' = 12 cheats for ALIEN TRILOGY).
    // Kept within printable ASCII ('0'..'~').
    private const int MaxCount = 0x7E - '0';

    private static readonly byte[] s_templateRecord = Encoding.ASCII.GetBytes("--- New Game ---\0" + "00");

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
        while (p < rom.Length && !IsPadding(rom, p))
        {
            int q = p;
            if (!TryReadGame(rom, ref q, out var game))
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

        foreach (var game in doc.Games.Where(g => !string.IsNullOrWhiteSpace(g.Title)))
        {
            var master = game.Cheats.Where(IsMasterCode).ToList();
            var masterLines = master.SelectMany(c => c.Lines).ToList();
            CheckCount(masterLines.Count, $"Game '{game.Title}' has {masterLines.Count} master code lines");

            var records = new List<(byte[] Name, bool Enabled, List<CodeLine> Lines)>();
            foreach (var cheat in game.Cheats.Where(c => !IsMasterCode(c)))
            {
                string name = cheat.Name ?? string.Empty;
                bool enabled = true;
                if (name.EndsWith(" .off", StringComparison.Ordinal))
                {
                    enabled = false;
                    name = name.Substring(0, name.Length - 5);
                }

                byte[] nameBytes = cheat.NameRaw != null && Gameshark.DecodeCheatName(cheat.NameRaw, s_tokens) == name
                    ? cheat.NameRaw
                    : Gameshark.EncodeCheatName(name, s_tokens);

                var lines = cheat.IsNoCodeNote ? new List<CodeLine>() : cheat.Lines.ToList();
                foreach (int count in SplitLines(cheat, lines.Count))
                {
                    records.Add((nameBytes, enabled, lines.Take(count).ToList()));
                    lines = lines.Skip(count).ToList();
                }
            }

            CheckCount(records.Count, $"Game '{game.Title}' needs {records.Count} cheat records");

            WriteAsciiZ(buf, game.Title);
            buf.Add((byte)('0' + records.Count));
            buf.Add((byte)('0' + masterLines.Count));
            WriteLines(buf, start, masterLines);

            foreach (var (nameBytes, enabled, lines) in records)
            {
                buf.AddRange(nameBytes);
                buf.Add(0x00);
                buf.Add((byte)('0' + lines.Count));
                buf.Add((byte)(enabled ? '1' : '0'));
                WriteLines(buf, start, lines);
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

        int idx = rom.AsSpan().IndexOf(s_templateRecord);
        if (idx < 0)
            return false;

        start = idx + s_templateRecord.Length;
        return true;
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
        while (p < rom.Length && !IsPadding(rom, p) && TryReadGame(rom, ref p, out _))
            count++;
        return count;
    }

    private static bool TryReadGame(byte[] rom, ref int p, out GameEntry game)
    {
        game = new GameEntry();

        if (!TryReadZ(rom, ref p, 96, out var titleBytes) || titleBytes.Length == 0)
            return false;
        if (titleBytes.Any(b => b < 0x20 || b > 0x7E))
            return false;
        if (!TryReadCount(rom, p, out int cheatCount) || !TryReadCount(rom, p + 1, out int masterCount))
            return false;
        p += 2;

        game.Title = Encoding.ASCII.GetString(titleBytes);

        if (masterCount > 0)
        {
            var master = new CheatEntry { Name = MasterCodeName };
            if (!TryReadLines(rom, ref p, masterCount, master.Lines))
                return false;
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
            if (!TryReadLines(rom, ref p, lineCount, lines))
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
                continue;
            }

            var cheat = new CheatEntry
            {
                NameRaw = nameBytes,
                Name = Gameshark.DecodeCheatName(nameBytes, s_tokens) + (flag == (byte)'0' ? " .off" : ""),
                IsNoCodeNote = lineCount == 0,
            };
            cheat.Lines.AddRange(lines);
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

    private static bool TryReadLines(byte[] rom, ref int p, int count, List<CodeLine> lines)
    {
        if (count == 0)
            return true;

        while (p % 4 != 0)
        {
            if (p >= rom.Length || rom[p] != 0x00)
                return false;
            p++;
        }

        if (p + count * 8 > rom.Length)
            return false;

        for (int i = 0; i < count; i++)
        {
            if (rom[p + 6] != 0x00 || rom[p + 7] != 0x00)
                return false;
            uint addr = (uint)(rom[p] | rom[p + 1] << 8 | rom[p + 2] << 16 | rom[p + 3] << 24);
            ushort val = (ushort)(rom[p + 4] | rom[p + 5] << 8);
            lines.Add(new CodeLine { Address = addr, Value = val });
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
    private static void WriteLines(List<byte> buf, int start, IList<CodeLine> lines)
    {
        if (lines.Count == 0)
            return;

        while ((start + buf.Count) % 4 != 0)
            buf.Add(0x00);

        foreach (var line in lines)
        {
            buf.Add((byte)(line.Address & 0xFF));
            buf.Add((byte)((line.Address >> 8) & 0xFF));
            buf.Add((byte)((line.Address >> 16) & 0xFF));
            buf.Add((byte)((line.Address >> 24) & 0xFF));
            buf.Add((byte)(line.Value & 0xFF));
            buf.Add((byte)((line.Value >> 8) & 0xFF));
            buf.Add(0x00);
            buf.Add(0x00);
        }
    }

    private static void SetTail(RomDocument doc, byte[] tail)
    {
        s_rawTrailingTail.AddOrUpdate(doc, tail);
    }
}
