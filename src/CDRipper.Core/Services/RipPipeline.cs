using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed record RipResult(
    string LocalFolder,
    string? ExportedTo,
    IReadOnlyList<string> Files,
    string? HiddenTrackFile,
    AccurateRipResult? AccurateRip,
    RipStats Stats,
    IReadOnlyDictionary<int, string> TrackVerification,
    string Summary);

/// <summary>Runs a complete rip: read → verify → encode → log → export. UI-independent.</summary>
public sealed class RipPipeline
{
    private readonly CdDriveService _drive;
    private readonly AccurateRipService _accurateRip;
    private readonly EncoderService _encoder;
    private readonly ExportService _export;

    public RipPipeline(CdDriveService? drive = null, AccurateRipService? accurateRip = null, EncoderService? encoder = null, ExportService? export = null)
    {
        _drive = drive ?? new CdDriveService();
        _accurateRip = accurateRip ?? new AccurateRipService();
        _encoder = encoder ?? new EncoderService();
        _export = export ?? new ExportService();
    }

    public static string? Validate(DiscInfo? disc, AlbumMetadata album, AppSettings settings)
    {
        if (disc is null) return "Read the inserted audio CD first.";
        if (string.IsNullOrWhiteSpace(album.Artist) || string.IsNullOrWhiteSpace(album.Album)) return "Artist and album are required. Review the album details first.";
        if (album.Tracks.Count != disc.Tracks.Count) return $"The disc has {disc.Tracks.Count} tracks but the track list has {album.Tracks.Count}. Read the disc again.";
        if (string.IsNullOrWhiteSpace(settings.LocalStagingFolder)) return "Choose a local staging folder in Settings.";
        try { EncoderService.ResolveEncoder(settings.OutputFormat, settings); }
        catch (FileNotFoundException ex) { return ex.Message; }
        return null;
    }

    public async Task<RipResult> RunAsync(DiscInfo disc, AlbumMetadata album, AppSettings settings, IProgress<RipProgress>? progress, Action<string>? stage, CancellationToken ct)
    {
        if (Validate(disc, album, settings) is { } problem) throw new InvalidOperationException(problem);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var albumFolder = Path.Combine(settings.LocalStagingFolder, PathSafety.Segment(album.Artist), PathSafety.Segment(album.Album) + " - " + stamp);
        var raw = Path.Combine(albumFolder, ".raw");
        Directory.CreateDirectory(albumFolder);
        var format = EncoderService.NormalizeFormat(settings.OutputFormat);

        var options = new RipOptions(settings.DriveReadOffset, settings.SecureMode, settings.SecureMode && settings.UseC2);
        stage?.Invoke("Reading audio from the CD…");
        var rip = await _drive.RipToWaveAsync(disc, raw, options, progress, ct);

        string? hiddenWave = null;
        if (settings.RipHiddenTrack && disc.HasHiddenTrack)
        {
            stage?.Invoke("Reading the hidden track before track 1…");
            hiddenWave = await _drive.RipHiddenTrackAsync(disc, raw, options, rip.Stats, progress, ct);
        }

        AccurateRipResult? accurateRip = null;
        if (settings.VerifyAccurateRip)
        {
            stage?.Invoke("Checking the rip against AccurateRip…");
            accurateRip = await _accurateRip.VerifyAsync(disc, rip.Files, ct);
        }

        stage?.Invoke($"Encoding to {format}…");
        var outputs = await _encoder.EncodeAsync(rip.Files, album, albumFolder, settings, progress, ct);
        string? hiddenOutput = null;
        if (hiddenWave is not null)
        {
            var hidden = new TrackMetadata { Number = 0, Title = "Hidden Track", Artist = album.Artist };
            hiddenOutput = await _encoder.EncodeTrackAsync(hiddenWave, album, hidden, disc.Tracks.Count, albumFolder, settings, outputs.ToList(), ct);
        }
        try { Directory.Delete(raw, true); } catch (IOException) { }

        if (File.Exists(album.CoverPath))
        {
            var extension = Path.GetExtension(album.CoverPath).ToLowerInvariant();
            File.Copy(album.CoverPath, Path.Combine(albumFolder, "cover" + extension), true);
            if (extension is ".jpg" or ".jpeg") File.Copy(album.CoverPath, Path.Combine(albumFolder, "folder.jpg"), true);
        }
        RipLogWriter.WriteLog(albumFolder, disc, album, options, rip.Stats, accurateRip, outputs, format, hiddenOutput);
        RipLogWriter.WriteCue(albumFolder, album, outputs, hiddenOutput);
        await File.WriteAllTextAsync(Path.Combine(albumFolder, "album.json"), JsonSerializer.Serialize(album, new JsonSerializerOptions { WriteIndented = true }), ct);

        string? exported = null;
        if (settings.DestinationKind != DestinationKinds.None)
        {
            stage?.Invoke("Copying the album to your library…");
            exported = await _export.ExportAsync(albumFolder, album, settings, progress, ct);
            if (exported is not null && !settings.KeepLocalCopy)
            {
                try { Directory.Delete(albumFolder, true); } catch (IOException) { }
            }
        }

        var verification = BuildTrackVerification(disc, accurateRip, rip.Stats, settings.SecureMode);
        var summary = accurateRip?.Message ?? "AccurateRip verification is turned off.";
        if (rip.Stats.TotalSuspectSectors > 0) summary += $" {rip.Stats.TotalSuspectSectors} sectors could not be read consistently; see rip.log.";
        if (hiddenOutput is not null) summary += " A hidden track before track 1 was saved as track 00.";
        return new RipResult(albumFolder, exported, outputs, hiddenOutput, accurateRip, rip.Stats, verification, summary);
    }

    public static IReadOnlyDictionary<int, string> BuildTrackVerification(DiscInfo disc, AccurateRipResult? accurateRip, RipStats stats, bool secureMode)
    {
        var map = new Dictionary<int, string>();
        foreach (var track in disc.Tracks)
        {
            var parts = new List<string>();
            var result = accurateRip?.Tracks.FirstOrDefault(t => t.TrackNumber == track.Number);
            if (result is not null)
                parts.Add(result.Matched ? $"✓ AccurateRip ({result.Confidence})" : accurateRip!.DiscFound ? "✗ No AccurateRip match" : "Not in AccurateRip");
            if (stats.SuspectSectorsByTrack.TryGetValue(track.Number, out var suspect) && suspect > 0) parts.Add($"⚠ {suspect} suspect sectors");
            else if (secureMode) parts.Add("Secure read OK");
            map[track.Number] = string.Join(" · ", parts);
        }
        return map;
    }
}
