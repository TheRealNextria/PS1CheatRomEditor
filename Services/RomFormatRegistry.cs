namespace XplorerCheatEditorWinForms.Services;

public static class RomFormatRegistry
{
    private static readonly List<IRomFormat> _formats = new()
    {
        new GameSharkCdx(),
        new GameShark199(),
        new Gameshark(),
        new Equalizer(),
        new Gameshark(headerScan: true),
        new Xplorer(),
    };

    public static IRomFormat? Detect(byte[] rom, out string reason)
    {
        foreach (var f in _formats)
        {
            if (f.TryProbe(rom, out reason))
                return f;
        }
        reason = "Unknown / unsupported ROM format (for now).";
        return null;
    }
}
