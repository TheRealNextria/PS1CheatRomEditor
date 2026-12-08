using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Identifies the cheat cartridge through Unirom, read-only from the PC side.
/// Unirom 8 has its own cart detection (JEDEC chip ID, Xplorer registers, Datel V3 SRAM test),
/// normally run from its "Status &amp; Settings" menu. NOPS has no command that reports it, so we
/// call Unirom's two detection functions with /jal and read the variables they fill with /dump.
/// The addresses were taken from the Unirom 8.0.K executables; another build is recognised by
/// its chip table and otherwise only the cartridge header is used.
/// </summary>
public static class CartDetectService
{
    public enum DumpMethod
    {
        Unknown,
        /// <summary>One linear dump from 0x1F000000.</summary>
        Linear,
        /// <summary>Datel V2 layout: 128 KB at 0x1F000000 and 128 KB at 0x1F040000.</summary>
        DatelV2Split,
        /// <summary>Datel V3: two 256 KB banks selected through 0x1F060030.</summary>
        DatelV3Banked,
        /// <summary>Xplorer/Xploder: size from the firmware version (roms.json).</summary>
        Xplorer,
    }

    public sealed class Result
    {
        public bool Success { get; init; }
        public string? Error { get; init; }

        /// <summary>Unirom build the variables were read from, or null when not recognised.</summary>
        public string? UniromBuild { get; init; }
        /// <summary>False when Unirom had no detection result (its ID bytes were still 00 00).</summary>
        public bool ChipDetected { get; init; }
        public byte ChipId0 { get; init; }
        public byte ChipId1 { get; init; }
        public string ChipName { get; init; } = "";
        public int ChipSizeBytes { get; init; }
        /// <summary>Unirom's cart type: -1 unknown, 0 generic, 1 Datel V2, 2 Datel V3, 3 Xplorer, 4 Xplorer 2 chips.</summary>
        public int UniromCartType { get; init; }
        public string Brand { get; init; } = "";
        public DumpMethod Method { get; init; }
        /// <summary>Dump size in bytes (for Xplorer the chip size; the firmware decides the real size).</summary>
        public int DumpSizeBytes { get; init; }
        /// <summary>Text for the user: what was found and why this dump method.</summary>
        public string Summary { get; init; } = "";
    }

    private sealed record UniromBuildInfo(string Name, uint ChipTable, uint Globals, uint GetEepromId, uint DetectCartType);

    // Unirom 8.0.K. The boot disc runs unirom_b.exe (loaded at 0x801B0000); unirom_r.exe is the
    // same code at 0x801D0000. Globals: +0x1002/3 chip ID, +0x1004 size, +0x1168 cart type.
    private static readonly UniromBuildInfo[] s_builds =
    {
        new("Unirom 8.0.K (boot disc)", 0x801CD130, 0x801D1000, 0x801B0E74, 0x801B10D8),
        new("Unirom 8.0.K", 0x801ED130, 0x801F1000, 0x801D0E74, 0x801D10D8),
    };

    // First entry of Unirom's chip table: AMD AM29F010 (01 20), 128 KB, rows of 128, flags 0x18.
    private static readonly byte[] s_chipTableSignature =
        { 0x01, 0x20, 0, 0, 0x00, 0x00, 0x02, 0x00, 0x80, 0, 0, 0, 0x18, 0, 0, 0 };

    private const int GlobalsLength = 0x170;
    private const int CartTypeOffset = 0x168;

    // Unirom 8.0.K chip table: ID, name, size, what Unirom says it is used in.
    private static readonly (byte Id0, byte Id1, string Name, int SizeKb, string UsedIn)[] s_chips =
    {
        (0x01, 0x20, "AMD AM29F010", 128, "GameHunter, etc"),
        (0x1F, 0xD5, "Atmel 29C010A", 128, "Action Replay, etc"),
        (0x1F, 0x35, "Atmel 29LV010A", 128, ""),
        (0x1F, 0xDA, "Atmel 29C020", 256, ""),
        (0x1F, 0xBA, "Atmel 29BV020", 256, ""),
        (0x1F, 0xA4, "Atmel 29C040A", 512, "Xplorer FX 2"),
        (0x1F, 0xC4, "Atmel 29xV040A", 512, ""),
        (0xBF, 0x07, "SST 29EE010", 128, "Smart Cartridge?"),
        (0xBF, 0x08, "SST 29xE010", 128, ""),
        (0xBF, 0x22, "SST 29EE010A", 128, ""),
        (0xBF, 0x23, "SST 29xE010A", 128, ""),
        (0xBF, 0x10, "SST 29EE020", 256, "Datel V2, Xplorer gen 1, 2-chip Xplorer"),
        (0xBF, 0x12, "SST 29xE020", 256, "Datel V2, Xplorer gen 1, 2-chip Xplorer"),
        (0xBF, 0x24, "SST 29EE020A", 256, ""),
        (0xBF, 0x25, "SST 2xEE020A", 256, ""),
        (0xBF, 0x04, "SST 28SF040", 512, "AR/GS Pro"),
        (0xDA, 0xC1, "Winbond 29EE01x", 128, "Password Cart, PSKey"),
        (0xDA, 0x45, "Winbond 29C020", 256, ""),
        (0xDA, 0x46, "Winbond 29C040", 512, "Xplorer FX1"),
        (0xD0, 0x01, "CSI CAT28F010N", 128, "GameHunter/Password"),
        (0xD0, 0x04, "Sanyo LE28C1001", 128, "Pro Power Replay?"),
        (0xBF, 0xB6, "SST 39SF020", 256, "Datel V3"),
        (0xBF, 0xD7, "SST 39VF040", 512, "homebrew?"),
    };

    public static async Task<Result> DetectAsync(string nopsExe, string comPort, Action<string>? onLine = null, CancellationToken ct = default)
    {
        if (!File.Exists(nopsExe))
            return new Result { Success = false, Error = $"NOPS.exe not found:\n{nopsExe}" };

        var log = new NopsLog();
        onLine = log.Wrap(onLine);

        // 1. Which Unirom build is running?
        UniromBuildInfo? build = null;
        foreach (var b in s_builds)
        {
            var table = await ReadAsync(nopsExe, comPort, b.ChipTable, s_chipTableSignature.Length, onLine, ct).ConfigureAwait(false);
            if (table == null)
                return Fail("Could not read from the PlayStation.", log);
            if (table.AsSpan().SequenceEqual(s_chipTableSignature))
            {
                build = b;
                break;
            }
        }

        // 2. Let Unirom detect the cart, the same two calls its Status & Settings menu makes.
        byte[]? globals = null;
        if (build != null)
        {
            await NopsCartridgeService.RunNopsAsync(nopsExe, $"/jal 0x{build.GetEepromId:X8} {comPort}", onLine, ct).ConfigureAwait(false);
            await NopsCartridgeService.RunNopsAsync(nopsExe, $"/jal 0x{build.DetectCartType:X8} {comPort}", onLine, ct).ConfigureAwait(false);
            globals = await ReadAsync(nopsExe, comPort, build.Globals, GlobalsLength, onLine, ct).ConfigureAwait(false);
        }

        // 3. Cartridge header: the "... is not licensed" text names the brand.
        var header = await ReadAsync(nopsExe, comPort, 0x1F000000, 0x100, onLine, ct).ConfigureAwait(false);
        if (header == null)
            return Fail("Could not read the cartridge header.", log);
        string brand = BrandFromHeader(header);

        byte id0 = 0, id1 = 0;
        int chipSize = 0, cartType = -1;
        if (globals != null)
        {
            id0 = globals[2];
            id1 = globals[3];
            chipSize = BitConverter.ToInt32(globals, 4);
            cartType = BitConverter.ToInt32(globals, CartTypeOffset);
        }
        bool detected = globals != null && !(id0 == 0 && id1 == 0) && chipSize > 0;

        var chip = s_chips.FirstOrDefault(c => c.Id0 == id0 && c.Id1 == id1);
        string chipName = chip.Name ?? $"unknown chip {id0:X2} {id1:X2}";

        DumpMethod method;
        int size;
        string why;
        if (detected)
        {
            switch (cartType)
            {
                case 1:
                    method = DumpMethod.DatelV2Split; size = 256 * 1024;
                    why = "Datel V2 layout (second 128 KB at 0x1F040000)";
                    break;
                case 2:
                    method = DumpMethod.DatelV3Banked; size = 512 * 1024;
                    why = "Datel V3 (two 256 KB banks)";
                    break;
                case 3:
                case 4:
                    method = DumpMethod.Xplorer; size = chipSize;
                    why = "Xplorer (size from the firmware version)";
                    break;
                case 0:
                    method = DumpMethod.Linear; size = chipSize;
                    why = "generic cart, linear dump";
                    break;
                default:
                    method = DumpMethod.Unknown; size = chipSize;
                    why = "Unirom does not know this cart type";
                    break;
            }
        }
        else
        {
            // No Unirom result: only Xplorer can still be handled (by its version string).
            bool isXplorer = brand.StartsWith("Xplorer", StringComparison.OrdinalIgnoreCase);
            method = isXplorer ? DumpMethod.Xplorer : DumpMethod.Unknown;
            size = 0;
            why = build == null
                ? "this Unirom version is not supported for chip detection (Unirom 8.0.K is)"
                : "Unirom returned no chip ID";
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Cartridge: {(brand.Length > 0 ? brand : "unknown")}");
        if (detected)
        {
            sb.AppendLine($"Chip: {chipName} ({id0:X2} {id1:X2}), {chipSize / 1024} KB");
            if (!string.IsNullOrEmpty(chip.UsedIn))
                sb.AppendLine($"Unirom: {chip.UsedIn}");
        }
        sb.Append($"Dump: {why}");

        return new Result
        {
            Success = true,
            UniromBuild = build?.Name,
            ChipDetected = detected,
            ChipId0 = id0,
            ChipId1 = id1,
            ChipName = detected ? chipName : "",
            ChipSizeBytes = chipSize,
            UniromCartType = cartType,
            Brand = brand,
            Method = method,
            DumpSizeBytes = size,
            Summary = sb.ToString(),
        };
    }

    /// <summary>Brand from the text after "Licensed by Sony Computer Entertainment Inc." at 0x04.</summary>
    public static string BrandFromHeader(byte[] header)
    {
        int len = Math.Min(header.Length, 0x84);
        string text = len > 0x30 ? Encoding.ASCII.GetString(header, 0x30, len - 0x30) : "";

        static bool Has(string t, string s) => t.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has(text, "Xplorer") || Has(text, "Xploder") || Has(text, "Xterminator")) return "Xplorer / Xploder";
        if (Has(text, "Game Shark")) return "GameShark";
        if (Has(text, "Game Buster")) return "Game Buster";
        if (Has(text, "EQUALIZER") || Has(text, "Equnizer") || Has(text, "EquBlizer")) return "Equalizer";
        if (Has(text, "ActionReplay and") || Has(text, "Game Hunter") || Has(text, "Caetla")) return "Action Replay clone";
        if (Has(text, "Action Replay") || Has(text, "FRENCH Replay")) return "Action Replay";
        if (Has(text, "Mushroom Boy")) return "Datel (Game Booster / GB Hunter)";
        if (Has(text, "GAMARS") || Has(text, "GARMAS")) return "Gamars";

        // Otherwise the first words before "is NOT licensed" / "neither licensed".
        var clean = new string(text.Select(c => c >= 32 && c < 127 ? c : ' ').ToArray()).Trim();
        int cut = clean.IndexOf(" is ", StringComparison.OrdinalIgnoreCase);
        if (cut < 0) cut = clean.IndexOf(" neither", StringComparison.OrdinalIgnoreCase);
        if (cut < 0) cut = clean.IndexOf(" NOT", StringComparison.Ordinal);
        string name = cut > 0 ? clean.Substring(0, cut).Trim().Trim('(', ')') : "";
        // Skip texts that are not a name ("The previous statement is untrue...").
        return name.Length >= 3 && !name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name : "";
    }

    private static Result Fail(string what, NopsLog log)
    {
        string tail = log.Tail();
        return new Result
        {
            Success = false,
            Error = what + Environment.NewLine + Environment.NewLine
                + "Check that the PS1 is running Unirom and the cable / COM port are connected."
                + (tail.Length > 0 ? Environment.NewLine + Environment.NewLine + "Last NOPS output:" + Environment.NewLine + tail : ""),
        };
    }

    /// <summary>Reads memory through NOPS /dump; null when NOPS did not deliver the bytes.</summary>
    private static async Task<byte[]?> ReadAsync(string nopsExe, string comPort, uint address, int length, Action<string>? onLine, CancellationToken ct)
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"nops_read_{Guid.NewGuid():N}.bin");
        try
        {
            var r = await NopsCartridgeService.RunNopsAsync(nopsExe, $"/dump 0x{address:X8} 0x{length:X} \"{tmp}\" {comPort}", onLine, ct).ConfigureAwait(false);
            if (!r.Success || !File.Exists(tmp))
                return null;
            var bytes = await File.ReadAllBytesAsync(tmp, ct).ConfigureAwait(false);
            return bytes.Length == length ? bytes : null;
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
