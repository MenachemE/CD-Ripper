using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Combines official (MusicBrainz) metadata with AI-read cover text. Official data wins; AI fills gaps.</summary>
public static class MetadataMerger
{
    public static AlbumMetadata Merge(AlbumMetadata? official, AlbumMetadata? ai, int trackCount)
    {
        var result = new AlbumMetadata
        {
            Artist = Pick(official?.Artist, ai?.Artist),
            Album = Pick(official?.Album, ai?.Album),
            Date = Pick(official?.Date, ai?.Date),
            Label = Pick(official?.Label, ai?.Label),
            CatalogNumber = Pick(official?.CatalogNumber, ai?.CatalogNumber),
            Barcode = Pick(official?.Barcode, ai?.Barcode),
            ReleaseId = official?.ReleaseId ?? "",
            OtherText = Pick(ai?.OtherText, official?.OtherText),
            CoverPath = Pick(official?.CoverPath, ai?.CoverPath),
        };

        var count = trackCount > 0
            ? trackCount
            : Math.Max(official?.Tracks.Count ?? 0, ai?.Tracks.Count ?? 0);
        for (var number = 1; number <= count; number++)
        {
            var o = official?.Tracks.FirstOrDefault(t => t.Number == number);
            var a = ai?.Tracks.FirstOrDefault(t => t.Number == number);
            result.Tracks.Add(new TrackMetadata
            {
                Number = number,
                Title = Pick(o?.Title, a?.Title),
                Artist = Pick(o?.Artist, a?.Artist),
            });
        }

        var hasOfficial = official is not null;
        var hasAi = ai is not null && (ai.Artist.Length > 0 || ai.Album.Length > 0 || ai.Tracks.Count > 0);
        result.SourceSummary = (hasOfficial, hasAi) switch
        {
            (true, true) => "MusicBrainz, with gaps filled from the AI cover reading",
            (true, false) => "MusicBrainz",
            (false, true) => "AI cover reading",
            _ => "",
        };
        return result;
    }

    private static string Pick(string? preferred, string? fallback)
        => !string.IsNullOrWhiteSpace(preferred) ? preferred.Trim() : (fallback ?? "").Trim();
}
