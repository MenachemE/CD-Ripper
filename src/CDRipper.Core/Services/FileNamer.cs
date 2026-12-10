using System.Text.RegularExpressions;
using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Builds track file names from a template such as "{track:00} - {title}".</summary>
public static partial class FileNamer
{
    public const string DefaultTemplate = "{track:00} - {title}";

    [GeneratedRegex(@"\{(\w+)(?::([0#]+))?\}")]
    private static partial Regex Placeholder();

    public static string Format(string? template, AlbumMetadata album, TrackMetadata track, int trackTotal)
    {
        var pattern = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template;
        var text = Placeholder().Replace(pattern, m =>
        {
            var format = m.Groups[2].Success ? m.Groups[2].Value : null;
            return m.Groups[1].Value.ToLowerInvariant() switch
            {
                "track" => format is null ? track.Number.ToString() : track.Number.ToString(format),
                "tracktotal" => format is null ? trackTotal.ToString() : trackTotal.ToString(format),
                "title" => string.IsNullOrWhiteSpace(track.Title) ? $"Track {track.Number:00}" : track.Title,
                "artist" => string.IsNullOrWhiteSpace(track.Artist) ? album.Artist : track.Artist,
                "albumartist" => album.Artist,
                "album" => album.Album,
                "year" => album.Date.Length >= 4 ? album.Date[..4] : album.Date,
                "date" => album.Date,
                _ => m.Value,
            };
        });
        return PathSafety.Segment(text, $"Track {track.Number:00}");
    }
}
