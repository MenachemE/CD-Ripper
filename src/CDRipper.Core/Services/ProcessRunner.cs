using System.Diagnostics;

namespace CDRipper.Services;

internal static class ProcessRunner
{
    public static async Task RunAsync(string executable, IEnumerable<string> arguments, string friendlyName, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {friendlyName}.");
        var errorTask = process.StandardError.ReadToEndAsync(ct);
        var outputTask = process.StandardOutput.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        var error = (await errorTask).Trim();
        var output = (await outputTask).Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{friendlyName} failed (exit code {process.ExitCode}): {(error.Length > 0 ? error : output)}");
    }
}
