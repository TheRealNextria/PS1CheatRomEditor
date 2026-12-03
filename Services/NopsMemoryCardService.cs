using System.Diagnostics;
using System.Threading;

namespace XplorerCheatEditorWinForms.Services;

internal static class NopsMemoryCardService
{
    internal sealed record Result(bool Success, string? Error);

    public static async Task<Result> DumpMemoryCardAsync(
        string nopsExe,
        int cardIndex,
        string comPort,
        string outFile,
        IWin32Window owner,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        return await RunAsync(
            nopsExe,
            $"/mcdown {cardIndex} \"{outFile}\" {comPort}",
            owner,
            progress,
            cancellationToken);
    }

    public static async Task<Result> UploadMemoryCardAsync(
        string nopsExe,
        int cardIndex,
        string comPort,
        string inFile,
        IWin32Window owner,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        return await RunAsync(
            nopsExe,
            $"/mcup {cardIndex} \"{inFile}\" {comPort}",
            owner,
            progress,
            cancellationToken);
    }

    private static async Task<Result> RunAsync(
        string nopsExe,
        string arguments,
        IWin32Window owner,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(nopsExe))
            return new Result(false, $"NOPS.exe not found:\n{nopsExe}");

        var psi = new ProcessStartInfo
        {
            FileName = nopsExe,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        try
        {
            using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };

            proc.Start();

            var stdOutTask = Task.Run(async () =>
            {
                while (!proc.StandardOutput.EndOfStream)
                {
                    string? line = await proc.StandardOutput.ReadLineAsync();
                    if (!string.IsNullOrWhiteSpace(line))
                        progress?.Invoke(line);
                }
            }, cancellationToken);

            var stdErrTask = Task.Run(async () =>
            {
                while (!proc.StandardError.EndOfStream)
                {
                    string? line = await proc.StandardError.ReadLineAsync();
                    if (!string.IsNullOrWhiteSpace(line))
                        progress?.Invoke(line);
                }
            }, cancellationToken);

            await proc.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdOutTask, stdErrTask);

            if (proc.ExitCode != 0)
                return new Result(false, $"NOPS exited with code {proc.ExitCode}.");

            return new Result(true, null);
        }
        catch (OperationCanceledException)
        {
            return new Result(false, "Operation cancelled.");
        }
        catch (Exception ex)
        {
            return new Result(false, ex.Message);
        }
    }
}
