using System.Diagnostics;
using System.IO;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed class FlacEncoderService
{
    public string ExecutablePath => Path.Combine(AppContext.BaseDirectory, "tools", "flac.exe");

    public async Task<IReadOnlyList<string>> EncodeAsync(IReadOnlyList<string> waveFiles, AlbumMetadata album, string destination, string? fileNameTemplate, IProgress<RipProgress>? progress, CancellationToken ct)
    {
        if (!File.Exists(ExecutablePath))
            throw new FileNotFoundException("The FLAC encoder is missing. Reinstall CD Ripper using the complete installer.", ExecutablePath);
        Directory.CreateDirectory(destination);
        var result = new List<string>();
        for (var i = 0; i < waveFiles.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var number = i + 1;
            var track = album.Tracks.FirstOrDefault(x => x.Number == number)
                ?? new TrackMetadata { Number = number, Title = $"Track {number:00}", Artist = album.Artist };
            var output = UniquePath(destination, FileNamer.Format(fileNameTemplate, album, track, waveFiles.Count), number, result);

            var args = new List<string> { "-8", "-f", "--silent", "--verify" };
            Add(args, "TITLE", track.Title);
            Add(args, "ARTIST", string.IsNullOrWhiteSpace(track.Artist) ? album.Artist : track.Artist);
            Add(args, "ALBUM", album.Album);
            Add(args, "ALBUMARTIST", album.Artist);
            Add(args, "TRACKNUMBER", number.ToString());
            Add(args, "TRACKTOTAL", waveFiles.Count.ToString());
            Add(args, "DATE", album.Date);
            Add(args, "LABEL", album.Label);
            Add(args, "CATALOGNUMBER", album.CatalogNumber);
            Add(args, "BARCODE", album.Barcode);
            Add(args, "MUSICBRAINZ_ALBUMID", album.ReleaseId);
            if (File.Exists(album.CoverPath)) args.Add($"--picture={album.CoverPath}");
            args.Add($"--output-name={output}");
            args.Add(waveFiles[i]);

            progress?.Report(new RipProgress(number, waveFiles.Count, 0, $"Encoding track {number:00} to FLAC"));
            await Run(args, ct);
            if (!File.Exists(output) || new FileInfo(output).Length == 0) throw new IOException($"FLAC did not produce {output}.");
            result.Add(output);
            progress?.Report(new RipProgress(number, waveFiles.Count, 100, $"Encoded track {number:00}"));
        }
        return result;
    }

    private static string UniquePath(string folder, string baseName, int number, List<string> existing)
    {
        var path = Path.Combine(folder, baseName + ".flac");
        return existing.Contains(path, StringComparer.OrdinalIgnoreCase) ? Path.Combine(folder, $"{baseName} ({number}).flac") : path;
    }

    private static void Add(List<string> args, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) args.Add($"--tag={key}={value}");
    }

    private async Task Run(IEnumerable<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ExecutablePath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start FLAC encoder.");
        var errorTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        var error = await errorTask;
        if (process.ExitCode != 0) throw new InvalidOperationException($"FLAC encoding failed: {error.Trim()}");
    }
}
