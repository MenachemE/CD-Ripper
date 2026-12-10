using System.IO;
using System.Text;
using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Writes an EAC-style extraction log and a cue sheet next to the ripped tracks.</summary>
public static class RipLogWriter
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static string WriteLog(string folder, DiscInfo disc, AlbumMetadata album, RipOptions options, RipStats stats, AccurateRipResult? accurateRip, IReadOnlyList<string> outputFiles)
    {
        var sb = new StringBuilder();
        var version = typeof(RipLogWriter).Assembly.GetName().Version?.ToString() ?? "unknown";
        sb.AppendLine($"CD Ripper {version} extraction log");
        sb.AppendLine($"Date: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine();
        sb.AppendLine($"Artist: {album.Artist}");
        sb.AppendLine($"Album: {album.Album}");
        if (!string.IsNullOrWhiteSpace(album.ReleaseId)) sb.AppendLine($"MusicBrainz release: {album.ReleaseId}");
        sb.AppendLine();
        sb.AppendLine($"Drive: {disc.DriveLetter}");
        sb.AppendLine($"Read offset correction: {options.ReadOffsetSamples} samples");
        sb.AppendLine($"Read mode: {(options.SecureMode ? "Secure (double read, re-read on mismatch)" : "Burst")}");
        sb.AppendLine($"MusicBrainz disc ID: {disc.MusicBrainzDiscId}");
        var (id1, id2, cddb) = AccurateRipService.ComputeDiscIds(disc);
        sb.AppendLine($"AccurateRip disc ID: {disc.Tracks.Count:000}-{id1:x8}-{id2:x8}-{cddb:x8}");
        sb.AppendLine();

        for (var i = 0; i < disc.Tracks.Count; i++)
        {
            var track = disc.Tracks[i];
            sb.AppendLine($"Track {track.Number:00}");
            if (i < outputFiles.Count) sb.AppendLine($"  File: {Path.GetFileName(outputFiles[i])}");
            sb.AppendLine($"  Start sector: {track.StartLba}  Length: {track.Duration.ToString(@"mm\:ss")} ({track.SectorCount} sectors)");
            if (options.SecureMode)
            {
                var suspect = stats.SuspectSectorsByTrack.GetValueOrDefault(track.Number);
                sb.AppendLine(suspect == 0 ? "  Secure read: OK" : $"  Secure read: {suspect} suspect sectors (reads never agreed)");
            }
            var ar = accurateRip?.Tracks.FirstOrDefault(t => t.TrackNumber == track.Number);
            if (ar is not null)
            {
                sb.AppendLine($"  AccurateRip CRC v1 {ar.CrcV1:X8}  v2 {ar.CrcV2:X8}");
                sb.AppendLine(ar.Matched
                    ? $"  AccurateRip: accurately ripped (confidence {ar.Confidence})"
                    : accurateRip!.DiscFound ? "  AccurateRip: NO MATCH" : "  AccurateRip: disc not in database");
            }
            sb.AppendLine();
        }

        if (accurateRip is not null) sb.AppendLine(accurateRip.Message);
        if (options.SecureMode)
            sb.AppendLine(stats.TotalSuspectSectors == 0
                ? $"Secure read: no errors ({stats.RereadBlocks} blocks needed re-reading)."
                : $"Secure read: {stats.TotalSuspectSectors} suspect sectors. These tracks may contain audible errors.");
        sb.AppendLine("End of log");

        var path = Path.Combine(folder, "rip.log");
        File.WriteAllText(path, sb.ToString(), Utf8);
        return path;
    }

    public static string WriteCue(string folder, AlbumMetadata album, IReadOnlyList<string> outputFiles)
    {
        static string Quote(string? value) => "\"" + (value ?? "").Replace('"', '\'') + "\"";
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(album.Date)) sb.AppendLine($"REM DATE {album.Date}");
        if (!string.IsNullOrWhiteSpace(album.ReleaseId)) sb.AppendLine($"REM MUSICBRAINZ_ALBUMID {album.ReleaseId}");
        sb.AppendLine($"PERFORMER {Quote(album.Artist)}");
        sb.AppendLine($"TITLE {Quote(album.Album)}");
        for (var i = 0; i < outputFiles.Count; i++)
        {
            var number = i + 1;
            var track = album.Tracks.FirstOrDefault(t => t.Number == number);
            sb.AppendLine($"FILE {Quote(Path.GetFileName(outputFiles[i]))} WAVE");
            sb.AppendLine($"  TRACK {number:00} AUDIO");
            sb.AppendLine($"    TITLE {Quote(track?.Title)}");
            sb.AppendLine($"    PERFORMER {Quote(string.IsNullOrWhiteSpace(track?.Artist) ? album.Artist : track!.Artist)}");
            sb.AppendLine("    INDEX 01 00:00:00");
        }
        var path = Path.Combine(folder, "album.cue");
        File.WriteAllText(path, sb.ToString(), Utf8);
        return path;
    }
}
