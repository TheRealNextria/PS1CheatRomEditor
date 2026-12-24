using System.IO.Ports;
using System.Text;
using Microsoft.Win32;

namespace XplorerCheatEditorWinForms.Services;

/// <summary>
/// Reads and writes the GameShark CDX memory card (RP2040-Zero firmware) over USB serial.
/// Protocol (bytes, no line ending on commands):
///   'i'  -> "GSCDX &lt;protocol&gt; &lt;store size&gt;\r\n"
///   'd'  -> "GSDUMP &lt;size&gt;\r\n", &lt;size&gt; raw bytes, u32 LE sum of those bytes
///   'w' &lt;block&gt; &lt;4096 bytes&gt; &lt;u32 LE sum&gt; -> "OK" | "ERR timeout|sum|flash"
/// Only ports of a Raspberry Pi Pico serial device (VID 2E8A, PID 000A) are ever opened, and only
/// one that answers 'i' counts as a card. Never use 1200 baud: that reboots the Zero into BOOTSEL.
/// </summary>
public static class GsCdxCardService
{
    public const int BlockSize = 4096;
    private const int BaudRate = 115200;

    public sealed record Card(string Port, int Protocol, int StoreSize);

    public sealed record WriteResult(int BlocksWritten, string BackupPath);

    /// <summary>COM ports of connected Pico serial devices (VID 2E8A, PID 000A).</summary>
    public static string[] GetCandidatePorts()
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (map != null)
                foreach (var name in map.GetValueNames())
                    if (map.GetValue(name) is string port && port.Length > 0)
                        present.Add(port);
        }
        catch { }

        var result = new List<string>();
        try
        {
            // The serial port sits on an interface of the composite device: VID_2E8A&PID_000A&MI_00.
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            foreach (var dev in root?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (!dev.StartsWith("VID_2E8A&PID_000A", StringComparison.OrdinalIgnoreCase))
                    continue;
                using var usb = root!.OpenSubKey(dev);
                foreach (var instance in usb?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var p = usb!.OpenSubKey(instance + @"\Device Parameters");
                    if (p?.GetValue("PortName") is string port && present.Contains(port) &&
                        !result.Contains(port, StringComparer.OrdinalIgnoreCase))
                        result.Add(port);
                }
            }
        }
        catch { }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result.ToArray();
    }

    /// <summary>Asks every candidate port for 'i'; returns the ones that answer as a CDX card.</summary>
    public static async Task<List<Card>> FindCardsAsync(CancellationToken ct = default)
    {
        var cards = new List<Card>();
        foreach (var port in GetCandidatePorts())
        {
            ct.ThrowIfCancellationRequested();
            var card = await Task.Run(() => TryIdentify(port), ct).ConfigureAwait(false);
            if (card != null) cards.Add(card);
        }
        return cards;
    }

    private static Card? TryIdentify(string port)
    {
        try
        {
            using var s = Open(port);
            s.Write("i");
            string line = ReadLine(s, 1500);
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0] != "GSCDX" || !int.TryParse(parts[1], out int protocol))
                return null;
            int size = parts.Length >= 3 && int.TryParse(parts[2], out int sz) ? sz : 131072;
            return new Card(port, protocol, size);
        }
        catch
        {
            return null; // busy port, no answer (older firmware), not a card
        }
    }

    /// <summary>Reads the whole store of the card. Nothing on the card changes.</summary>
    public static Task<byte[]> ReadAsync(Card card, Action<string>? log = null, Action<int>? progress = null, CancellationToken ct = default)
        => Task.Run(() =>
        {
            using var s = Open(card.Port);
            return ReadStore(s, card.StoreSize, log, progress, ct);
        }, ct);

    /// <summary>
    /// Writes a CDX image to the card: reads the card and saves it as a backup first, writes only the
    /// 4 KB blocks that differ, then reads the card again and compares.
    /// </summary>
    public static Task<WriteResult> WriteAsync(Card card, byte[] image, string backupDir,
        Action<string>? log = null, Action<int>? progress = null, CancellationToken ct = default)
    {
        string? invalid = Validate(image, card.StoreSize);
        if (invalid != null)
            throw new InvalidOperationException(invalid);

        return Task.Run(() =>
        {
            using var s = Open(card.Port);

            log?.Invoke("Reading the card for a backup…");
            byte[] old = ReadStore(s, card.StoreSize, log, p => progress?.Invoke(p / 3), ct);

            Directory.CreateDirectory(backupDir);
            string backup = Path.Combine(backupDir, $"cdx_backup_{DateTime.Now:yyyyMMdd_HHmmss}.bin");
            File.WriteAllBytes(backup, old);
            log?.Invoke($"Backup: {backup}");

            var changed = Enumerable.Range(0, card.StoreSize / BlockSize)
                .Where(n => !old.AsSpan(n * BlockSize, BlockSize).SequenceEqual(image.AsSpan(n * BlockSize, BlockSize)))
                .ToList();

            for (int i = 0; i < changed.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                int n = changed[i];
                log?.Invoke($"Writing block {n}…");
                var packet = new byte[1 + 1 + BlockSize + 4];
                packet[0] = (byte)'w';
                packet[1] = (byte)n;
                Buffer.BlockCopy(image, n * BlockSize, packet, 2, BlockSize);
                uint sum = 0;
                for (int k = 0; k < BlockSize; k++) sum += image[n * BlockSize + k];
                BitConverter.GetBytes(sum).CopyTo(packet, 2 + BlockSize);
                s.Write(packet, 0, packet.Length);

                string answer = ReadLine(s, 5000);
                if (answer != "OK")
                    throw new IOException($"Writing block {n} failed: \"{answer}\". The card backup is at {backup}.");
                progress?.Invoke(33 + (i + 1) * 33 / Math.Max(1, changed.Count));
            }

            log?.Invoke("Reading the card again to verify…");
            byte[] check = ReadStore(s, card.StoreSize, log, p => progress?.Invoke(66 + p / 3), ct);
            if (!check.AsSpan().SequenceEqual(image))
                throw new IOException($"Verification failed: the card differs from the list that was written. The card backup is at {backup}.");

            progress?.Invoke(100);
            return new WriteResult(changed.Count, backup);
        }, ct);
    }

    /// <summary>Null when the image may be written to a card; otherwise the reason it may not.</summary>
    public static string? Validate(byte[] image, int storeSize)
    {
        if (image.Length != storeSize)
            return $"The image is {image.Length} bytes; the card holds {storeSize} bytes.";
        if (!new GameSharkCdx().TryProbe(image, out _))
            return "This is not a valid GameShark CDX image (header or checksum is wrong).";
        return null;
    }

    private static byte[] ReadStore(SerialPort s, int expectedSize, Action<string>? log, Action<int>? progress, CancellationToken ct)
    {
        s.DiscardInBuffer();
        s.Write("d");
        string header = ReadLine(s, 3000);
        if (header != $"GSDUMP {expectedSize}")
            throw new IOException($"Unexpected answer from the card: \"{header}\".");

        var data = new byte[expectedSize];
        int got = 0, lastPct = -1;
        while (got < data.Length)
        {
            ct.ThrowIfCancellationRequested();
            int n = s.Read(data, got, data.Length - got);
            got += n;
            int pct = (int)(got * 100L / data.Length);
            if (pct != lastPct) { progress?.Invoke(pct); lastPct = pct; }
        }

        var tail = new byte[4];
        for (int got4 = 0; got4 < 4;)
            got4 += s.Read(tail, got4, 4 - got4);

        uint sum = 0;
        foreach (byte b in data) sum += b;
        if (sum != BitConverter.ToUInt32(tail, 0))
            throw new IOException("The transfer from the card failed (checksum mismatch). Try again.");

        log?.Invoke($"Read {data.Length} bytes from the card.");
        return data;
    }

    private static SerialPort Open(string port)
    {
        var s = new SerialPort(port, BaudRate)
        {
            // The Pico only sends over USB serial while DTR is set.
            DtrEnable = true,
            RtsEnable = true,
            ReadTimeout = 5000,
            WriteTimeout = 5000,
            ReadBufferSize = 1 << 18,
            WriteBufferSize = 1 << 14,
            Encoding = Encoding.ASCII,
        };
        s.Open();
        Thread.Sleep(50);
        s.DiscardInBuffer();
        return s;
    }

    /// <summary>Reads one line ending in \n (a \r before it is dropped).</summary>
    private static string ReadLine(SerialPort s, int timeoutMs)
    {
        int old = s.ReadTimeout;
        s.ReadTimeout = timeoutMs;
        try
        {
            var sb = new StringBuilder();
            while (true)
            {
                int c = s.ReadByte();
                if (c < 0 || c == '\n') break;
                if (c != '\r') sb.Append((char)c);
                if (sb.Length > 200) break;
            }
            return sb.ToString().Trim();
        }
        finally
        {
            s.ReadTimeout = old;
        }
    }
}
