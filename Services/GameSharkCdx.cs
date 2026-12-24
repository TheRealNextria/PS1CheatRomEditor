using System.Runtime.CompilerServices;
using XplorerCheatEditorWinForms.Models;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Code list of a GameShark CDX memory card (128 KB flash image).
/// Block 0 (0x0000) starts with "GT". Block 1 (0x1000, 4 KB) holds the code list:
///   u16 LE checksum (16-bit sum of bytes 0x1008 .. 0x1000+length-1)
///   u16 LE length (includes this 8-byte header)
///   AD DE 00 00
///   records in the GameShark Pro 3.x layout (see <see cref="Gameshark"/>)
///   optionally AD DE 00 00 as end marker (counted in length and checksum)
/// The rest of the block is 00.
/// </summary>
public sealed class GameSharkCdx : IRomFormat
{
    private const int BlockStart = 0x1000;
    private const int BlockSize = 0x1000;
    private const int HeaderSize = 8;
    private const int ListStart = BlockStart + HeaderSize;

    private static readonly ConditionalWeakTable<RomDocument, object> s_endMarker = new();

    public string FormatId => "gameshark_cdx";

    public static bool IsCdx(byte[] rom) => TryReadHeader(rom, out _, out _);

    public bool TryProbe(byte[] rom, out string reason)
    {
        if (TryReadHeader(rom, out int length, out bool checksumOk) && checksumOk)
        {
            reason = $"Matched GameShark CDX memory card code list ({length} bytes at 0x{BlockStart:X}).";
            return true;
        }

        reason = "No GameShark CDX code list found.";
        return false;
    }

    public RomDocument Parse(string sourcePath, byte[] rom)
    {
        if (!TryReadHeader(rom, out int length, out bool checksumOk))
            throw new InvalidOperationException("No GameShark CDX code list found.");
        if (!checksumOk)
            throw new InvalidOperationException("The checksum of the GameShark CDX code list is wrong.");

        int end = BlockStart + length;
        var games = Gameshark.ReadGames(rom, ListStart, end, int.MaxValue, p => IsEndMarker(rom, p, end), out int lastGood);

        bool hasMarker = IsEndMarker(rom, lastGood, end);
        int parsedEnd = hasMarker ? lastGood + 4 : lastGood;
        if (parsedEnd != end)
            throw new InvalidOperationException(
                $"The GameShark CDX code list could not be read completely (stopped at 0x{lastGood:X}, list ends at 0x{end:X}). Saving it would damage the list.");

        var doc = new RomDocument
        {
            FormatId = FormatId,
            SourcePath = sourcePath,
            RomBytes = rom,
            CheatBlockOffset = ListStart,
            CheatBlockEndOffset = end,
        };
        doc.Games.AddRange(games);
        if (hasMarker)
            s_endMarker.AddOrUpdate(doc, true);
        return doc;
    }

    public byte[] Build(RomDocument doc)
    {
        var list = BuildList(doc);
        int length = HeaderSize + list.Count;
        if (length > BlockSize)
            throw new InvalidOperationException(
                $"The GameShark CDX code list grew too large ({length} bytes) for its 4 KB block.");

        byte[] rom = (byte[])doc.RomBytes.Clone();
        for (int i = ListStart; i < BlockStart + BlockSize; i++)
            rom[i] = 0x00;
        for (int i = 0; i < list.Count; i++)
            rom[ListStart + i] = list[i];

        int sum = 0;
        foreach (byte b in list)
            sum += b;

        rom[BlockStart + 0] = (byte)(sum & 0xFF);
        rom[BlockStart + 1] = (byte)((sum >> 8) & 0xFF);
        rom[BlockStart + 2] = (byte)(length & 0xFF);
        rom[BlockStart + 3] = (byte)(length >> 8);
        rom[BlockStart + 4] = 0xAD;
        rom[BlockStart + 5] = 0xDE;
        rom[BlockStart + 6] = 0x00;
        rom[BlockStart + 7] = 0x00;
        return rom;
    }

    /// <summary>Bytes of block 1 the list would use, including the 8-byte header.</summary>
    public static int GetUsedBytes(RomDocument doc) => HeaderSize + BuildList(doc).Count;

    public static int Capacity => BlockSize;

    private static List<byte> BuildList(RomDocument doc)
    {
        var list = Gameshark.BuildGameList(doc, out _);
        if (s_endMarker.TryGetValue(doc, out _))
            list.AddRange(new byte[] { 0xAD, 0xDE, 0x00, 0x00 });
        return list;
    }

    private static bool IsEndMarker(byte[] rom, int p, int end) =>
        p + 4 <= end && rom[p] == 0xAD && rom[p + 1] == 0xDE && rom[p + 2] == 0x00 && rom[p + 3] == 0x00;

    private static bool TryReadHeader(byte[] rom, out int length, out bool checksumOk)
    {
        length = 0;
        checksumOk = false;
        if (rom == null || rom.Length < BlockStart + BlockSize)
            return false;
        if (rom[0] != (byte)'G' || rom[1] != (byte)'T')
            return false;
        if (rom[BlockStart + 4] != 0xAD || rom[BlockStart + 5] != 0xDE || rom[BlockStart + 6] != 0x00 || rom[BlockStart + 7] != 0x00)
            return false;

        length = rom[BlockStart + 2] | (rom[BlockStart + 3] << 8);
        if (length < HeaderSize || length > BlockSize)
            return false;

        int sum = 0;
        for (int i = ListStart; i < BlockStart + length; i++)
            sum += rom[i];
        checksumOk = (sum & 0xFFFF) == (rom[BlockStart] | (rom[BlockStart + 1] << 8));
        return true;
    }
}
